using System.Runtime.InteropServices;
using Immutive.ValueCollections;
using MathNet.Numerics;
using MathNet.Numerics.Interpolation;
using MathNet.Numerics.LinearAlgebra;
using MathNet.Numerics.LinearAlgebra.Double;
using MathNet.Numerics.LinearAlgebra.Factorization;

Control.UseManaged();
Control.MaxDegreeOfParallelism=1;
Validate();
if (args.Contains("--check")) return;

var rhs=Enumerable.Range(0,8).Select(i=>DenseVector.Create(64,j=>0.125*i+j)).ToArray();
var first=MatrixData(64);
var other=first.SetItem(0,first[0]+1);
var auto=new Formulas.Auto();
var manual=new ByHand();
// The raw array is mutable even when it happens to stay unchanged for this run.
// Hand code buys the same guarantee with a private copy and a bitwise scan per call.
var mutable=first.AsSpan().ToArray();
var scan=new ScanBeforeReuse();
Measure.Run("math-lu-mutable",256,
    i=>Digest(Formulas.Mutable(mutable,64,rhs[i&7])),
    i=>Digest(auto.Mutable(mutable,64,rhs[i&7])),
    i=>Digest(scan.Solve(mutable,64,rhs[i&7])));
var checkedArrays=new Formulas.Auto(verifyArrays:true);
Measure.Run("math-lu-checked",256,
    i=>Digest(Formulas.Mutable(mutable,64,rhs[i&7])),
    i=>Digest(checkedArrays.Mutable(mutable,64,rhs[i&7])),
    i=>Digest(scan.Solve(mutable,64,rhs[i&7])));
Measure.Run("math-lu",256,
    i=>Digest(Formulas.Solve(first,64,rhs[i&7])),
    i=>Digest(auto.Solve(first,64,rhs[i&7])),
    i=>Digest(manual.Solve(first,64,rhs[i&7])));
Measure.Run("math-lu-update",256,
    i=>Digest(Formulas.Solve((i&1)==0?first:other,64,rhs[i&7])),
    i=>Digest(auto.Solve((i&1)==0?first:other,64,rhs[i&7])),
    i=>Digest(manual.Solve((i&1)==0?first:other,64,rhs[i&7])));
Measure.Run("math-lu-cold",256,
    i=>Digest(Formulas.Solve(first,64,rhs[i&7])),
    i=>Digest(new Formulas.Auto().Solve(first,64,rhs[i&7])),
    i=>Digest(new ByHand().Solve(first,64,rhs[i&7])));

var x=new ValueArray<double>(Enumerable.Range(0,2048).Select(i=>(double)i));
var y=new ValueArray<double>(Enumerable.Range(0,2048).Select(i=>i*1.5));
Measure.Run("math-spline",1024,
    i=>Bits(Formulas.Estimate(x,y,i+0.5)),
    i=>Bits(auto.Estimate(x,y,i+0.5)),
    i=>Bits(manual.Estimate(x,y,i+0.5)),fastRepeats:128);

static ValueArray<double> MatrixData(int n) => new(Enumerable.Range(0,n*n)
    .Select(i=>i%n==i/n ? n+1.0 : ((i*31)%7-3)*0.125));
static long Bits(double v) => BitConverter.DoubleToInt64Bits(v);
static long Digest(Vector<double> v) => Bits(v[0])^Bits(v[v.Count-1]);

static void Validate()
{
    static void Check(bool ok,string name)
    {
        if (!ok) throw new InvalidOperationException(name);
    }
    static void Same(Vector<double> expected,Vector<double> result)
    {
        Check(expected.Count==result.Count && expected.GetType()==result.GetType(),"shape");
        for (int i=0;i<result.Count;i++) Check(Bits(expected[i])==Bits(result[i]),"vector bits");
    }
    static string Failure(Action call)
    {
        try { call(); }
        catch (Exception ex) { return $"{ex.GetType()}:{(ex as ArgumentException)?.ParamName}"; }
        throw new InvalidOperationException("expected exception");
    }

    var a=new Formulas.Auto();
    var verified=new ScanBeforeReuse();
    var arrays=new Formulas.Auto(verifyArrays:true);
    var h=new ByHand();
    var raw=new double[]{2,0,0,4};
    var v=new ValueArray<double>(raw);
    var b=DenseVector.OfArray([2,4]);
    Same(Formulas.Solve(v,2,b),a.Solve(v,2,b));
    raw[0]=10; b[0]=8;
    var z=a.Solve(v,2,b);
    Same(Formulas.Solve(v,2,b),z);
    z[0]=123; // the caller owns this result
    Same(Formulas.Solve(v,2,b),a.Solve(v,2,b));
    Check(a.Admissions==1 && a.Hits==2,"unexpected LU reuse");
    var changed=v.SetItem(0,3);
    Same(Formulas.Solve(changed,2,b),a.Solve(changed,2,b));
    Check(a.Admissions==2 && a.Hits==2,"missed A update");
    var shortB=DenseVector.Create(1,1);
    Check(Failure(()=>Formulas.Solve(v,2,shortB))==Failure(()=>a.Solve(v,2,shortB)),"rhs exception");
    Check(Failure(()=>Formulas.Solve(v,3,b))==Failure(()=>a.Solve(v,3,b)),"shape exception");
    for (int i=0;i<4;i++)
    {
        raw[0]++;
        Same(Formulas.Mutable(raw,2,b),a.Mutable(raw,2,b));
        Same(Formulas.Mutable(raw,2,b),arrays.Mutable(raw,2,b));
        Same(Formulas.Mutable(raw,2,b),arrays.Mutable((double[])raw.Clone(),2,b));
        Same(Formulas.Mutable(raw,2,b),verified.Solve(raw,2,b));
        Same(Formulas.Mutable(raw,2,b),verified.Solve(raw,2,b));
        Same(Formulas.ReadOnly(raw,2,b),a.ReadOnly(raw,2,b));
        Same(Formulas.Solve(v,2,b),a.Effect(v,2,b));
    }
    Check(arrays.Admissions==4 && arrays.Hits==4,"edits, distinct arrays with identical content");
    Check(Failure(()=>Formulas.Mutable(raw,2,shortB))==Failure(()=>arrays.Mutable(raw,2,shortB)),"array rhs");
    Check(Failure(()=>Formulas.Mutable(raw,3,b))==Failure(()=>arrays.Mutable(raw,3,b)),"array shape");
    Same(Formulas.Solve(v,2,b),a.Decorated(v,2,b));
    var initialized=new Initialized.Auto();
    Same(Formulas.Solve(v,2,b),initialized.Compute(v,2,b));
    Check(Formulas.Calls==5 && initialized.Admissions==0,"type initializer skipped");
    Control.MaxDegreeOfParallelism=2;
    Same(Formulas.Solve(changed,2,b),a.Solve(changed,2,b));
    Same(Formulas.Mutable(raw,2,b),arrays.Mutable(raw,2,b));
    Check(arrays.Admissions==4 && arrays.Hits==4,"array guard");
    Control.MaxDegreeOfParallelism=1;
    Check(Formulas.Calls==5 && a.Admissions==2 && a.Hits==2,"unsafe recognition");
    foreach (int n in new[]{1,2,7,16,64,257})
    {
        var data=MatrixData(n);
        for (int i=0;i<3;i++)
        {
            var rhs=DenseVector.Create(n,j=>j*0.375+i);
            var expected=Formulas.Solve(data,n,rhs);
            Same(expected,a.Solve(data,n,rhs));
            Same(expected,h.Solve(data,n,rhs));
        }
    }
    Check(a.Admissions==7 && a.Hits==12,"matrix bound");

    ValueArray<double> x=[0,1,2], y=[0,2,1];
    foreach (var values in new[]{y,y.SetItem(0,10),y})
    foreach (var t in new[]{-1.0,0.0,0.5,1.0,1.5,2.0,100.0})
    {
        long expected=Bits(Formulas.Estimate(x,values,t));
        Check(Bits(a.Estimate(x,values,t))==expected && Bits(h.Estimate(x,values,t))==expected,"spline bits");
    }
    var yp=y.ToArray();
    Check(a.MutableCurve(x,yp,0.5)==1,"initial ordinate");
    yp[0]=10;
    Check(a.MutableCurve(x,yp,0.5)==6,"mutated ordinate");
    Check(a.Admissions==10 && a.Hits==30,"spline guard");
    // Distinct snapshots may compare equal. A custom comparer cannot be used
    // as evidence that the matrix coefficients are identical.
    var near=EqualityComparer<double>.Create((u,w)=>System.Math.Floor(u)==System.Math.Floor(w), _=>0);
    var u=new ValueArray<double>([1.25],near);
    var w=u.SetItem(0,1.75);
    Check(u.Equals(w),"custom comparer");
    var unit=DenseVector.Create(1,1);
    Same(Formulas.Solve(u,1,unit),a.Solve(u,1,unit));
    Same(Formulas.Solve(w,1,unit),a.Solve(w,1,unit));
    Check(a.Admissions==12 && a.Hits==30,"comparer must not alias snapshots");
    var singular=new Formulas.Auto();
    foreach (ValueArray<double> matrix in new ValueArray<double>[] {
        [1,2,2,4], [0,0,0,0], [double.NaN,1,-0.0,1], [1,double.PositiveInfinity,1,1],
        [double.NegativeInfinity,-1,0,1], [0,2,1,0]
    })
    {
        // Keep whatever the managed backend returned, including NaN payloads.
        var expected=Formulas.Solve(matrix,2,b);
        Same(expected,singular.Solve(matrix,2,b));
        Same(expected,singular.Solve(matrix,2,b));
        Same(expected,h.Solve(matrix,2,b));
        var coefficients=matrix.AsSpan().ToArray();
        Same(expected,arrays.Mutable(coefficients,2,b));
        Same(expected,arrays.Mutable(coefficients,2,b));
        Same(expected,verified.Solve(coefficients,2,b));
    }
    Check(arrays.Admissions==10 && arrays.Hits==10,"array special values");
    foreach (var coeff in new[]{0.0,-0.0,double.NaN,BitConverter.Int64BitsToDouble(0x7ff8000000000001)})
    {
        raw[1]=coeff;
        Same(Formulas.Mutable(raw,2,b),arrays.Mutable(raw,2,b));
    }
    Check(arrays.Admissions==14 && arrays.Hits==10,"bitwise distinction");
    Check(singular.Admissions==6 && singular.Hits==6,"special values");
    Console.WriteLine($"PASS Math.NET {typeof(DenseMatrix).Assembly.GetName().Version} managed. LU/spline hits={a.Hits+singular.Hits} builds={a.Admissions+singular.Admissions}. Checked arrays hits={arrays.Hits} builds={arrays.Admissions}. Matrix edge cases bit-exact. By default mutable, read-only, decorated, initialized and effectful calls stayed direct.");
}

// Independent optimized reference for the validated benchmark inputs only.
// Use a direct span copy, and no provider or input checks on this known workload.
internal sealed class ByHand
{
    private ValueArray<double>? key, xs, ys;
    private LU<double>? factors;
    private LinearSpline? curve;

    internal Vector<double> Solve(ValueArray<double> data,int n,DenseVector rhs)
    {
        if (!ReferenceEquals(data,key))
        {
            factors=new DenseMatrix(n,n,data.AsSpan().ToArray()).LU();
            key=data;
        }
        return factors!.Solve(rhs);
    }

    internal double Estimate(ValueArray<double> x,ValueArray<double> y,double t)
    {
        if (!ReferenceEquals(x,xs) || !ReferenceEquals(y,ys))
        {
            curve=LinearSpline.InterpolateSorted(x.AsSpan().ToArray(),y.AsSpan().ToArray());
            (xs,ys)=(x,y);
        }
        return curve!.Interpolate(t);
    }
}

internal sealed class ScanBeforeReuse
{
    private double[]? saved;
    private LU<double>? factors;
    internal Vector<double> Solve(double[] data,int n,DenseVector rhs)
    {
        if (saved is null || !MemoryMarshal.AsBytes(saved.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(data.AsSpan())))
        {
            var copy=(double[])data.Clone();
            factors=new DenseMatrix(n,n,copy).LU();
            saved=copy;
        }
        return factors!.Solve(rhs);
    }
}
