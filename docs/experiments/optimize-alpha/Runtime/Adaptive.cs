using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Immutive.Optimize;

// Each generated call site owns one instance per calling thread. Never replay
// a user call. Count only successful measured operations, not time between calls.
internal sealed class Meter
{
    private const int Batches=7, Batch=32, Interval=32768;
    private readonly string name;
    private readonly bool force, off;
    private int round, index, wait, wins;
    private long a, b;
    private bool selected;
    private readonly Counts? counters;
    internal bool Enabled => !off;
    internal void Block(ref int seen)
    {
        seen=65; // go directly to the original method from now on
        if (counters!=null) counters.Blocked=off ? "disabled" : "unsupported-body";
    }

    internal Meter(string name)
    {
        this.name=name;
        force=Config.Mode=="force";
        off=Config.Mode=="off" || Config.Disabled;
        if (Config.Report)
        {
            counters=new Counts(name);
            AppDomain.CurrentDomain.ProcessExit+=counters.Print;
        }
    }

    internal void Bypass()
    {
        if (counters!=null) counters.Skips++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool Choose(out long stamp)
    {
        if (counters!=null) counters.Eligible++;
        stamp=0;
        if (off) return false;
        if (force) return true;
        if (wait>0)
        {
            wait--;
            return selected;
        }
        // Alternate AB / BA to reduce drift; each side sees both parities.
        bool candidate=(index>=Batch) ^ ((round&1)!=0);
        stamp=Stopwatch.GetTimestamp();
        return candidate;
    }

    // Returns true on a decision against retention.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal bool Record(long stamp, bool optimized, ref int seen)
    {
        long cost=Stopwatch.GetTimestamp()-stamp;
        if (optimized) b+=cost; else a+=cost;
        if (++index<2*Batch) return false;
        if (b < a*0.8 && a-b > 15.0*Batch*Stopwatch.Frequency/1e9) wins++;
        a=b=0; index=0;
        if (++round<Batches) return false;
        selected=wins>=5;
        if (counters!=null)
        {
            if (selected) counters.Accepts++; else counters.Declines++;
            if (Config.Trace)
                Console.Error.WriteLine($"IMOPT {name} calls={counters.Eligible} wins={wins}/7 {(selected?"use":"pass")}");
        }
        wait=selected ? Interval : 0;
        // The generated branch goes directly to the original method for a
        // rejected trial. These calls incur neither sampling nor dispatch.
        if (!selected) seen=64-Interval;
        round=wins=0;
        return !selected;
    }

    internal void Mismatch()
    {
        if (!selected || force || wait==0) return;
        wait=0;
        selected=false;
        if (counters!=null) counters.Resets++;
    }

    private sealed class Counts(string label)
    {
        internal long Eligible, Skips, Accepts, Declines, Resets;
        internal string? Blocked;
        private string Outcome => Blocked ?? (Eligible==0 ? "guard" : Config.Mode=="force" ?
            "forced" : Accepts+Declines==0 ? "sampling" : "measured");
        internal void Print(object? sender, EventArgs e)
        {
            try { Console.Error.WriteLine($"IMOPT {label} eligible={Eligible} skip={Skips} use={Accepts} pass={Declines} reset={Resets} mode={Config.Mode} reason={Outcome}"); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        }
    }
}

internal static class Config
{
    internal static readonly string Mode = Environment.GetEnvironmentVariable("IMMUTIVE_OPTIMIZE_MODE") switch
    {
        "off" => "off", "force" => "force", _ => "auto"
    };
    internal static readonly bool Disabled =
        AppContext.TryGetSwitch("Immutive.Optimize.Disable",out bool off) && off ||
        !RuntimeFeature.IsDynamicCodeCompiled || System.Reflection.Metadata.MetadataUpdater.IsSupported;
    internal static readonly bool Trace=Environment.GetEnvironmentVariable("IMMUTIVE_OPTIMIZE_REPORT")=="trace";
    internal static readonly bool Report=Trace || Environment.GetEnvironmentVariable("IMMUTIVE_OPTIMIZE_REPORT")=="1";
}

/// <summary>Per-thread adapter used by generated interceptors. Not for sharing across threads.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class TextSite<T>
{
    private readonly Meter meter;
    private readonly Func<string,T> raw;
    private readonly Func<string,T>? fast;
    private int misses;
    private readonly bool numeric;
    /// <summary>Checks the loaded delegate once the generated site is warm.</summary>
    public TextSite(string name, Func<string,T> method)
    {
        raw=method;
        meter=new(name);
        if (!meter.Enabled) return;
        var kind=Optimizer.Inspect(method.Method);
        numeric=kind==OptimizationKind.InvariantNumber;
        if (numeric || kind==OptimizationKind.FirstSegment) fast=Optimizer.Bind(method);
    }

    /// <summary>Runs one operation. Inputs are never replayed.</summary>
    public T Invoke(string text, ref int seen)
    {
        if (fast==null)
        {
            meter.Block(ref seen);
            return raw(text);
        }
        if (numeric && text is not {Length:<=128})
        {
            meter.Bypass();
            return raw(text);
        }
        bool use=meter.Choose(out long stamp);
        T result=use ? fast(text) : raw(text);
        if (stamp!=0 && meter.Record(stamp,use,ref seen) && numeric) Optimizer.Forget<T>();
        if (use && numeric && stamp==0 && Optimizer.Missed<T>())
        {
            if (++misses>=32) { meter.Mismatch(); misses=0; }
        }
        else misses=0;
        return result;
    }
}

/// <summary>Infrastructure for guarded invariant framework calls at one generated site.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class NumberSite<T>(string name) where T:struct,IParsable<T>
{
    private readonly Meter meter=new(name);
    private int misses;

    /// <summary>Preserves the supplied provider and skips caching custom or ambient providers.</summary>
    public T Parse(string text, IFormatProvider? provider, ref int seen)
    {
        if (!meter.Enabled)
        {
            meter.Block(ref seen);
            return T.Parse(text,provider);
        }
        if (!ReferenceEquals(provider,CultureInfo.InvariantCulture) || text is not {Length:<=128})
        {
            meter.Bypass();
            return T.Parse(text,provider);
        }
        bool use=meter.Choose(out long stamp);
        // Up to nine ASCII decimal digits always fit in the compact BigInteger
        // representation. No sign, culture or style handling required on this path.
        if (typeof(T)==typeof(System.Numerics.BigInteger))
        {
            var number=use && TrySmall(text,out int value)
                ? (T)(object)new System.Numerics.BigInteger(value) : T.Parse(text,provider);
            if (stamp!=0) meter.Record(stamp,use,ref seen);
            return number;
        }
        T cached=default;
        bool hit=use && Optimizer.TryLast(this,text,out cached);
        T result;
        if (hit) result=cached;
        else
        {
            result=T.Parse(text,provider);
            if (use) Optimizer.Remember(this,text,result);
        }
        if (stamp!=0 && meter.Record(stamp,use,ref seen)) Optimizer.Forget<T>();
        if (use && !hit && stamp==0)
        {
            if (++misses>=32) { meter.Mismatch(); misses=0; }
        }
        else misses=0;
        return result;
    }

    private static bool TrySmall(string text, out int value)
    {
        value=0;
        if (text.Length is <1 or >9) return false;
        foreach (char c in text)
        {
            int digit=c-'0';
            if ((uint)digit>9) return false;
            value=value*10+digit;
        }
        return true;
    }
}
