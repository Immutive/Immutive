using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Runtime.CompilerServices;

namespace StructuralView.Engine;

// 定義時に契約を検査し、表示時に翻訳と書式化を行う。
internal static class ReflectionPresentation
{
    internal static Func<object?, CultureInfo, string?>? Formatter(MemberInfo? member)
    {
        if (member?.GetCustomAttribute<DisplayFormatAttribute>(false) is not { } display) return null;
        var composite = display.DataFormatString;
        // NullDisplayText の既定値も空文字なので、明示指定した空文字と区別する。
        var explicitNullText = member.CustomAttributes.Single(a => a.AttributeType == typeof(DisplayFormatAttribute))
            .NamedArguments.Any(a => a.MemberName == nameof(DisplayFormatAttribute.NullDisplayText));
        var nullText = explicitNullText ? display.NullDisplayText : null;
        if (!string.IsNullOrEmpty(composite))
        {
            _ = string.Format(CultureInfo.InvariantCulture, composite, new object());
            return (value, culture) => value is null ? nullText : string.Format(culture, composite, value);
        }
        return (value, _) => value is null ? nullText : null;
    }

    internal static Func<CultureInfo,string?>? Label(MemberInfo member)
    {
        if (member.GetCustomAttribute<global::StructuralView.StructureLabelAttribute>(false) is { } current)
        {
            if (current.Provider is null) return _ => current.Text;
            var method = current.Provider.GetMethod(current.Method!, BindingFlags.Public | BindingFlags.Static,
                null, [typeof(CultureInfo)], null);
            if (method is null || method.ContainsGenericParameters || method.ReturnType != typeof(string))
                throw new InvalidOperationException($"Invalid structure label provider on {member.Name}.");
            return (Func<CultureInfo, string?>)method.CreateDelegate(typeof(Func<CultureInfo, string?>));
        }
        var display = member.GetCustomAttribute<DisplayAttribute>(false);
        var name = display?.Name;
        var resource = display?.ResourceType;
        if (resource is null) return name is null ? null : _ => name;
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
        if (string.IsNullOrWhiteSpace(name) || resource.ContainsGenericParameters ||
            resource.GetProperty(name, flags) is not { PropertyType: var type, GetMethod: { IsPublic: true, IsAbstract: false } getter }
            || type != typeof(string))
            throw new InvalidOperationException($"Invalid display resource on {member.Name}.");
        var read = getter.CreateDelegate<Func<string?>>();
        if (resource.GetCustomAttribute<System.CodeDom.Compiler.GeneratedCodeAttribute>()?.Tool ==
                "System.Resources.Tools.StronglyTypedResourceBuilder" &&
            resource.GetProperty("ResourceManager", flags) is { PropertyType: var managerType, GetMethod: { IsPublic: true } manager }
            && managerType == typeof(ResourceManager))
        {
            var getManager = manager.CreateDelegate<Func<ResourceManager>>();
            return culture => getManager().GetString(name, culture) ?? ReadResource(culture, read);
        }
        return culture => ReadResource(culture, read);
    }

    private static string? ReadResource(CultureInfo culture, Func<string?> read)
    {
        // Display の getter は任意の処理を持てる。リソース名からキーを推測しない。
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = culture;
            return read();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private sealed record EnumLabels(Func<object?,CultureInfo,string?>? Format);
    private static readonly ConditionalWeakTable<Type,EnumLabels> enumLabels=new();
    internal static Func<object?,CultureInfo,string?>? EnumFormatter(Type type)
    {
        type=Nullable.GetUnderlyingType(type)??type;
        if(!type.IsEnum)return null;
        return enumLabels.GetValue(type,BuildEnum).Format;
    }

    private static EnumLabels BuildEnum(Type type)
    {
        var labels=new Dictionary<object,Func<CultureInfo,string?>>();
        foreach(var field in type.GetFields(BindingFlags.Public|BindingFlags.Static).OrderBy(f=>f.MetadataToken))
        {
            var label=Label(field);
            if(label is not null)labels.TryAdd(field.GetValue(null)!,label);
        }
        Func<object?,CultureInfo,string?> exact=(value,culture)=>
            value is not null&&labels.TryGetValue(value,out var label)?label(culture):null;
        if(!type.IsDefined(typeof(FlagsAttribute),false))
            return new(labels.Count==0?null:exact);
        return (EnumLabels)typeof(ReflectionPresentation).GetMethod(nameof(BuildFlags),BindingFlags.NonPublic|BindingFlags.Static)!
            .MakeGenericMethod(type).Invoke(null,[exact])!;
    }

    private static EnumLabels BuildFlags<T>(Func<object?,CultureInfo,string?> exact) where T:struct,Enum
        => new((value,culture)=>value is T v?FormatFlags(v,
            ReflectionFlagsPlan<T>.Bits(v),ReflectionFlagsPlan<T>.FromBits,exact,culture):null);

    // Scalar and key rendering use the same per-bit labels as the set tree.
    // Zero is the only non-bit value for which an exact label is used.
    private static string FormatFlags<T>(T value,ulong bits,Func<ulong,T> fromBits,
        Func<object?,CultureInfo,string?> exact,CultureInfo culture) where T:struct,Enum
    {
        if(bits==0 || (bits & (bits-1))==0)
            return exact(value,culture) ?? value.ToString();
        var labels=new List<string>();
        while(bits!=0)
        {
            var flag=fromBits(InspectionRuntime.TakeLowestBit(ref bits));
            labels.Add(exact(flag,culture) ?? flag.ToString());
        }
        return string.Join(culture.TextInfo.ListSeparator+" ",labels);
    }
}
