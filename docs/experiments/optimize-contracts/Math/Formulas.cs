using Immutive.ValueCollections;
using MathNet.Numerics.Interpolation;
using MathNet.Numerics.LinearAlgebra;
using MathNet.Numerics.LinearAlgebra.Double;

internal static partial class Formulas
{
    public static Vector<double> Solve(ValueArray<double> a, int n, DenseVector b) =>
        DenseMatrix.OfColumnMajor(n,n,a).Solve(b);

    public static Vector<double> Mutable(double[] a, int n, DenseVector b) =>
        DenseMatrix.OfColumnMajor(n,n,a).Solve(b);

    public static Vector<double> ReadOnly(IReadOnlyList<double> a, int n, DenseVector b) =>
        DenseMatrix.OfColumnMajor(n,n,a).Solve(b);

    public static double Estimate(ValueArray<double> x, ValueArray<double> y, double t) =>
        LinearSpline.InterpolateSorted(x.ToArray(),y.ToArray()).Interpolate(t);

    public static double MutableCurve(ValueArray<double> x, double[] y, double t) =>
        LinearSpline.InterpolateSorted(x.ToArray(),y.ToArray()).Interpolate(t);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public static Vector<double> Decorated(ValueArray<double> a, int n, DenseVector b) =>
        DenseMatrix.OfColumnMajor(n,n,a).Solve(b);

    public static int Calls;
    private static int Tick(int n) { Calls++; return n; }

    public static Vector<double> Effect(ValueArray<double> a, int n, DenseVector b) =>
        DenseMatrix.OfColumnMajor(n,Tick(n),a).Solve(b);
}

internal static partial class Initialized
{
    static Initialized() => Formulas.Calls++;
    public static Vector<double> Compute(ValueArray<double> a, int n, DenseVector b) =>
        DenseMatrix.OfColumnMajor(n,n,a).Solve(b);
}
