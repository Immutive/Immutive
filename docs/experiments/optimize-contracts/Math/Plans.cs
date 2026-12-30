using System.Runtime.InteropServices;
using Immutive.ValueCollections;
using MathNet.Numerics;
using MathNet.Numerics.Interpolation;
using MathNet.Numerics.LinearAlgebra;
using MathNet.Numerics.LinearAlgebra.Double;
using MathNet.Numerics.LinearAlgebra.Factorization;
using MathNet.Numerics.Providers.LinearAlgebra;

// One entry per site in a caller-owned, single-threaded session. No matrix or
// spline escapes. All RHS vectors are read anew and each solve returns a fresh vector.
internal sealed class LuPlan
{
    private ValueArray<double>? last;
    private LU<double>? lu;
    private ILinearAlgebraProvider? provider;

    private static ILinearAlgebraProvider? Supported(int? count,int n,DenseVector rhs)
    {
        if (n is <1 or >256 || count!=n*n || rhs is null || rhs.Count!=n ||
            rhs.GetType()!=typeof(DenseVector) || Control.MaxDegreeOfParallelism!=1 ||
            LinearAlgebraControl.Provider is not ManagedLinearAlgebraProvider current ||
            current.GetType()!=typeof(ManagedLinearAlgebraProvider))
            return null;
        return current;
    }

    // Opt-in contract: no concurrent or reentrant writes for the duration of
    // this call. Edits between calls are allowed. Never retain the caller's array.
    public Vector<double> Run(double[] data, int n, DenseVector rhs,
        Func<double[],int,DenseVector,Vector<double>> original, ref int admissions, ref int hits)
    {
        if (Supported(data?.Length,n,rhs) is not {} current) return original(data!,n,rhs);
        // Bitwise comparison also distinguishes signed zero and NaN payloads.
        var snapshot=last is not null && MemoryMarshal.AsBytes(last.AsSpan())
            .SequenceEqual(MemoryMarshal.AsBytes(data.AsSpan())) ? last : new ValueArray<double>(data!);
        return Solve(snapshot,n,rhs,current,ref admissions,ref hits);
    }

    public Vector<double> Run(ValueArray<double> data, int n, DenseVector rhs,
        Func<ValueArray<double>,int,DenseVector,Vector<double>> original, ref int admissions, ref int hits)
    {
        if (Supported(data?.Count,n,rhs) is not {} current) return original(data!,n,rhs);
        return Solve(data!,n,rhs,current,ref admissions,ref hits);
    }

    private Vector<double> Solve(ValueArray<double> data,int n,DenseVector rhs,
        ILinearAlgebraProvider current,ref int admissions,ref int hits)
    {
        // Object identity matters: ValueArray equality can use a custom comparer.
        if (ReferenceEquals(last,data) && ReferenceEquals(provider,current))
        {
            hits++;
            return lu!.Solve(rhs);
        }
        var next=DenseMatrix.OfColumnMajor(n,n,data).LU();
        var result=next.Solve(rhs);
        (last,lu,provider)=(data,next,current);
        admissions++;
        return result;
    }
}

internal sealed class SplinePlan
{
    private ValueArray<double>? x0, y0;
    private LinearSpline? spline;

    public double Run(ValueArray<double> x, ValueArray<double> y, double t,
        Func<ValueArray<double>,ValueArray<double>,double,double> original, ref int admissions, ref int hits)
    {
        if (x is not {Count:>=2 and <=65536} || y is null || x.Count!=y.Count) return original(x!,y!,t);
        if (ReferenceEquals(x,x0) && ReferenceEquals(y,y0))
        {
            hits++;
            return spline!.Interpolate(t);
        }
        var next=LinearSpline.InterpolateSorted(x.ToArray(),y.ToArray());
        var result=next.Interpolate(t);
        (x0,y0,spline)=(x,y,next);
        admissions++;
        return result;
    }
}
