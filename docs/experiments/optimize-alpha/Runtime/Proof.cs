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
    internal static OptimizationKind Classify(MethodInfo method)
    {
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

            int Token(int offset) => BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(offset, 4));
            bool Calls(int offset, MethodInfo? expected) =>
                expected != null && method.Module.ResolveMethod(Token(offset)) == expected;

            var result = method.ReturnType;
            // ldarg.0, call InvariantCulture, call Parse(string,IFormatProvider), ret
            if ((result == typeof(int) || result == typeof(long) || result == typeof(double) || result == typeof(decimal)) &&
                il is [0x02, 0x28, _,_,_,0x0a, 0x28, _,_,_,0x0a, 0x2a] &&
                Calls(2, typeof(CultureInfo).GetProperty(nameof(CultureInfo.InvariantCulture))?.GetMethod) &&
                Calls(7, result.GetMethod(nameof(int.Parse), [typeof(string), typeof(IFormatProvider)])))
                return OptimizationKind.InvariantNumber;

            // IsNullOrEmpty(s) ? s : s.Split(new[] { '\r', '\n' }).FirstOrDefault()
            if (result == typeof(string) && il is [
                0x02, 0x28, _,_,_,0x0a, 0x2d,0x1c, // brtrue.s to ldarg.0 at offset 36
                0x02, 0x18, 0x8d, _,_,_,0x01,     // ldarg.0, ldc.i4.2, newarr Char
                0x25, 0x16, 0x1f,0x0d, 0x9d,      // [0] = CR
                0x25, 0x17, 0x1f,0x0a, 0x9d,      // [1] = LF
                0x6f, _,_,_,0x0a, 0x28, _,_,_,0x2b, 0x2a, 0x02, 0x2a] &&
                Calls(2, ((Func<string?,bool>)string.IsNullOrEmpty).Method) &&
                method.Module.ResolveType(Token(11)) == typeof(char) &&
                Calls(26, typeof(string).GetMethod(nameof(string.Split), [typeof(char[])])) &&
                Calls(31, ((Func<IEnumerable<string>,string?>)Enumerable.FirstOrDefault).Method))
                return OptimizationKind.FirstSegment;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException
            or BadImageFormatException or TypeLoadException or MemberAccessException or IOException
            or System.Security.SecurityException)
        {
            // No available body, unsupported runtime or unresolved dependency.
        }
        return OptimizationKind.Unsupported;
    }

    private static bool Plain(ParameterInfo p) => p.Attributes == ParameterAttributes.None &&
        p.GetRequiredCustomModifiers().Length == 0 && p.GetOptionalCustomModifiers().Length == 0;
}
