using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Interning;

static partial class Program
{
    private sealed class Marker;

    private sealed class Model<T> : IInternable<Model<T>>
    {
        public static Model<T> Normalize(InterningContext context, Model<T> value)
            => context.GetOrAdd<Model<T>, Key>(new(value));

        private readonly struct Key(Model<T> value) : IKey<Model<T>>
        {
            public int Hash => 0;
            public bool Matches(Model<T> other) => true;
            public Model<T> Build() => value;
        }
    }

    private static void Use<T>(InterningContext context)
    {
        Check(typeof(Model<T>).IsCollectible);
        var first = context.Intern(new Model<T>());
        Collect();
        context.Trim();
        Check(ReferenceEquals(first, context.Intern(new Model<T>())));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Unload(InterningContext context)
    {
        var alc = new AssemblyLoadContext("probe", isCollectible: true);
        var assembly = alc.LoadFromAssemblyPath(typeof(Program).Assembly.Location);
        var marker = assembly.GetType(typeof(Marker).FullName!, throwOnError: true)!;
        typeof(Program).GetMethod(nameof(Use), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(marker).Invoke(null, [context]);
        alc.Unload();
        return new WeakReference(alc, trackResurrection: true);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference HoldStrong()
    {
        var context = InterningContext.CreateStrong();
        var alc = Unload(context);
        Collect();
        Check(alc.IsAlive);
        GC.KeepAlive(context);
        return alc;
    }

    private static void CollectibleType()
    {
        AwaitRelease(HoldStrong());
        foreach (var context in new[] { InterningContext.CreateWeak(), InterningContext.DefaultWeak })
        {
            AwaitRelease(Unload(context));
            GC.KeepAlive(context);
        }
    }
}
