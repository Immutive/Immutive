// Independent integer-key model. Keys stand for already-resolved identity
// equivalence classes. Comparer correctness and dictionary behavior are outside this model.
method Partition(before: set<int>, after: set<int>)
  returns (removed: set<int>, matched: set<int>, added: set<int>)
  ensures removed == before - after
  ensures matched == before * after
  ensures added == after - before
  ensures removed + matched == before
  ensures matched + added == after
  ensures removed * matched == {} && removed * added == {} && matched * added == {}
{
  var pending := before + after;
  removed, matched, added := {}, {}, {};
  while pending != {}
    invariant pending <= before + after
    invariant removed == (before - after) - pending
    invariant matched == (before * after) - pending
    invariant added == (after - before) - pending
    decreases |pending|
  {
    var k :| k in pending;
    pending := pending - {k};
    if k in before {
      if k in after {
        matched := matched + {k};
      } else {
        removed := removed + {k};
      }
    } else {
      assert k in after;
      added := added + {k};
    }
  }
}

// The input consists of positions of keys visible on BOTH sides, in
// projected after order. Positions refer to projected before order.
// Distinctness follows from a one-to-one identity match.
predicate Inversion(xs: seq<int>)
{
  exists i,j :: 0 <= i < j < |xs| && xs[j] < xs[i]
}

method OrderVisibility(xs: seq<int>, total: nat) returns (visibility: int)
  requires |xs| <= total
  requires forall i :: 0 <= i < |xs| ==> 0 <= xs[i]
  ensures visibility == (if !Inversion(xs) then 0 else if |xs| == total then 2 else 1)
{
  var i := 0;
  var maximum := -1;
  var found := false;
  while i < |xs|
    invariant 0 <= i <= |xs|
    invariant i == 0 ==> maximum == -1
    invariant forall k :: 0 <= k < i ==> xs[k] <= maximum
    invariant i > 0 ==> exists k :: 0 <= k < i && xs[k] == maximum
    invariant found <==> (exists p,q :: 0 <= p < q < i && xs[q] < xs[p])
    decreases |xs| - i
  {
    if xs[i] < maximum {
      assert i > 0;
      var k :| 0 <= k < i && xs[k] == maximum;
      assert 0 <= k < i < i+1 && xs[i] < xs[k];
      found := true;
    } else if !found {
      forall p,q | 0 <= p < q < i+1
        ensures xs[p] <= xs[q]
      {
        if q == i {
          assert xs[p] <= maximum <= xs[i];
        } else {
          assert !(xs[q] < xs[p]);
        }
      }
    }
    if xs[i] >= maximum {
      maximum := xs[i];
      assert exists k :: 0 <= k < i+1 && xs[k] == maximum;
    } else {
      assert exists k :: 0 <= k < i+1 && xs[k] == maximum;
    }
    i := i + 1;
  }
  visibility := if !found then 0 else if |xs| == total then 2 else 1;
}

function Keys(xs: seq<int>): set<int>
{
  set x | x in xs
}

method EmitDigits(xs: seq<int>)
{
  var i := 0;
  while i < |xs|
    invariant 0 <= i <= |xs|
  {
    print xs[i];
    i := i + 1;
  }
}

method EmitPartition(before: seq<int>, after: seq<int>)
{
  var removed, matched, added := Partition(Keys(before), Keys(after));
  print "SV_MATCH|";
  EmitDigits(before);
  print "|";
  EmitDigits(after);
  print "|";
  var k := 0;
  while k < 3
    invariant 0 <= k <= 3
  {
    // 0 absent, 1 removed, 2 matched, 3 added.
    print (if k in removed then 1 else if k in matched then 2 else if k in added then 3 else 0);
    k := k + 1;
  }
  print "\n";
}

method EmitAfter(before: seq<int>, after: seq<int>)
  requires |after| <= 3
  decreases 3 - |after|
{
  EmitPartition(before, after);
  if |after| < 3 {
    var k := 0;
    while k < 3
      invariant 0 <= k <= 3
    {
      if k !in after {
        EmitAfter(before, after + [k]);
      }
      k := k + 1;
    }
  }
}

method EmitBefore(before: seq<int>)
  requires |before| <= 3
  decreases 3 - |before|
{
  EmitAfter(before, []);
  if |before| < 3 {
    var k := 0;
    while k < 3
      invariant 0 <= k <= 3
    {
      if k !in before {
        EmitBefore(before + [k]);
      }
      k := k + 1;
    }
  }
}

method EmitVisibility(prefix: seq<int>, total: nat)
  requires |prefix| <= total
  requires forall i :: 0 <= i < |prefix| ==> 0 <= prefix[i] < total
  decreases total - |prefix|
{
  var visibility := OrderVisibility(prefix, total);
  print "SV_VIS|", total, "|";
  EmitDigits(prefix);
  print "|", visibility, "\n";
  if |prefix| < total {
    var k := 0;
    while k < total
      invariant 0 <= k <= total
    {
      if k !in prefix {
        assert forall i :: 0 <= i < |prefix+[k]| ==> 0 <= (prefix+[k])[i] < total;
        EmitVisibility(prefix + [k], total);
      }
      k := k + 1;
    }
  }
}

method Main()
{
  EmitBefore([]);
  EmitVisibility([], 3);
  EmitVisibility([], 4);
}
