// Mathematical model: surviving keys are mapped to their old positions.
// The scan reports a violation of strict increasing order.
predicate Increasing(xs: seq<int>)
{
  forall i,j :: 0 <= i < j < |xs| ==> xs[i] < xs[j]
}

method Reordered(xs: seq<int>) returns (r: bool)
  ensures r <==> !Increasing(xs)
{
  var k := 0;
  r := false;
  while k < |xs| && !r
    invariant 0 <= k <= |xs|
    invariant !r ==> (forall i,j :: 0 <= i < j < k ==> xs[i] < xs[j])
    invariant r ==> !Increasing(xs)
    decreases |xs| - k
  {
    if k > 0 && xs[k-1] >= xs[k] {
      assert !Increasing(xs) by {
        if Increasing(xs) {
          assert xs[k-1] < xs[k];
        }
      }
      r := true;
    } else {
    forall i,j | 0 <= i < j < k+1
      ensures xs[i] < xs[j]
    {
      if j == k {
        assert k > 0;
        assert xs[k-1] < xs[k];
        if i < k-1 {
          assert xs[i] < xs[k-1];
        }
      } else {
        assert xs[i] < xs[j];
      }
    }
    }
    k := k+1;
  }
  if !r {
    assert k == |xs|;
    assert Increasing(xs);
  }
}

// Emit all partial permutations of four positions (65 vectors).
method Emit(prefix: seq<int>)
  requires |prefix| <= 4
  decreases 4 - |prefix|
{
  var result := Reordered(prefix);
  print "SV_ORDER|";
  var j := 0;
  while j < |prefix|
    invariant 0 <= j <= |prefix|
  {
    print prefix[j];
    j := j+1;
  }
  print "|", result, "\n";
  if |prefix| < 4 {
    var i := 0;
    while i < 4
      invariant 0 <= i <= 4
    {
      if i !in prefix {
        Emit(prefix + [i]);
      }
      i := i+1;
    }
  }
}

method Main()
{
  Emit([]);
}
