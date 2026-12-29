using System.Collections.Immutable;
using Immutive.Purity;
using Immutive.Immutability;
using Immutive.ValueCollections;

static void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException(label);
    Console.WriteLine(label);
}

var view = new View();
Input.Now = 7;
var before = view.Current;
Input.Now = 9;
Check(before == 7 && view.Current == 9, "Same object, same fields, getter 7 -> 9");
var arr = new int[] {7};
var trust = new TrustedView(new Buffer(arr));
arr[0] = 9;
Check(trust.Data.Values[0] == 9, "Trusted external state mutated through alias");
var x = 46341;
Check(Maths.Wide(x,x) == 2147488281L && Maths.Wrap(x,x) == -2147479015L, "Wide 2147488281, unchecked -2147479015");
try { _ = Maths.Late(x,x); throw new Exception("missing overflow"); }
catch (OverflowException) { Console.WriteLine("Late widening threw OverflowException"); }

var comparer = StringComparer.OrdinalIgnoreCase;
ValueDictionary<string,int> Dict(string k) => new([new(k,1)],comparer,EqualityComparer<int>.Default);
var a=Dict("BASE");
var b=Dict("base");
Check(a.Equals(b) && b.Equals(a) && a.GetHashCode()==b.GetHashCode(), "Equal values and hashes");
Check(((IImmutableDictionary<string,int>)a).TryGetKey("base",out var ka) && ((IImmutableDictionary<string,int>)b).TryGetKey("BASE",out var kb) && ka=="BASE" && kb=="base",
    "Observable representative keys BASE and base");
Check(a.SetItem("X",2).SetItem("Y",3).Equals(a.SetItem("Y",3).SetItem("X",2)) &&
    a.SetItem("X",2).Remove("X").Equals(a) && a.Count==1, "Distinct-key updates commute, fresh add/remove returns equal value");

static class Input { public static int Now; }
[Immutable] sealed class View { public int Current => Input.Now; }
[Immutable] sealed record Broken(int[] Values);
[Immutable] sealed record Open(IReadOnlyList<int> Values);
[AssumeImmutable] sealed record Buffer(int[] Values);
[Immutable] sealed record TrustedView(Buffer Data);
static class Maths
{
    [Pure] public static int Read() => Input.Now;
    [Pure] public static long Wrap(int p,int q) => unchecked(p*q);
    [Pure] public static long Wide(int p,int q) => checked((long)p*q);
    [Pure] public static long Late(int p,int q) => checked((long)(p*q));
}
