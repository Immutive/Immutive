namespace Immutive.StructuralView.Engine;

// Internal typed binding. A field's declared storage/basic type is validated
// before evaluation; a formatter never decides which field it is formatting.
internal sealed class CatalogFieldFormatter
{
    internal Type StorageType {get;}
    internal Type BasicType {get;}
    internal CatalogVariantDescriptor? Variant {get;}
    internal Func<object?,PresentationContext,string?> Format {get;}

    private CatalogFieldFormatter(Type storageType,Type basicType,CatalogVariantDescriptor? variant,
        Func<object?,PresentationContext,string?> format)
    {
        StorageType=storageType;
        BasicType=basicType;
        Variant=variant;
        Format=format;
    }

    internal static CatalogFieldFormatter Ordinary<T>(Func<T,PresentationContext,string?> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        return new(typeof(T),typeof(T),null,(value,context)=>formatter((T)value!,context));
    }

    internal static CatalogFieldFormatter Storage<T>(Func<T,PresentationContext,string?> formatter,
        CatalogVariantDescriptor? variant)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        if (variant is not null && variant.StorageType != typeof(T))
            throw new ArgumentException("Stored formatter type mismatch.", nameof(variant));
        return new(typeof(T), variant?.BasicType ?? typeof(T), variant,
            (value,context)=>formatter((T)value!,context));
    }

    internal static CatalogFieldFormatter VariantValue<TStorage,TBasic>(CatalogVariantDescriptor descriptor,
        Func<TStorage,(bool IsValue,TBasic Value)> extract,
        Func<TBasic,PresentationContext,string?> basic,
        Func<TStorage,PresentationContext,string?> other)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(extract);
        ArgumentNullException.ThrowIfNull(basic);
        ArgumentNullException.ThrowIfNull(other);
        if(descriptor.StorageType!=typeof(TStorage)||descriptor.BasicType!=typeof(TBasic))
            throw new ArgumentException("Variant formatter type mismatch.",nameof(descriptor));
        return new(typeof(TStorage),typeof(TBasic),descriptor,(value,context)=>
        {
            var storage=(TStorage)value!;
            // A null storage is not the Value(null) variant.
            if(storage is null)return other(storage,context);
            var result=extract(storage);
            return result.IsValue
                ? basic(result.Value,context)??DisplayFormatting.Format(result.Value,context.Culture)
                : other(storage,context);
        });
    }
}
