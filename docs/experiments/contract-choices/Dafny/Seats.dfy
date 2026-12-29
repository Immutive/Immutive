// Independent model. The whole observation is the reply and the new free count.
// Integers are mathematical. No correspondence with C# execution is assumed.
datatype Reply = Reply(accepted: bool, free: int)

predicate Valid(f: int) { 0 <= f <= 2 }

predicate LastSeat(f: int, reserve: bool) { f == 1 && reserve }

predicate Strict(f: int, reserve: bool, r: Reply)
{
  var requested := f + (if reserve then -1 else 1);
  (r.accepted <==> Valid(requested)) &&
  r.free == (if r.accepted then requested else f)
}

predicate Weak(f: int, reserve: bool, r: Reply)
{
  Strict(f, reserve, r) || (LastSeat(f, reserve) && r == Reply(false, f))
}

// A deterministic but unintended business rule.
predicate Wrong(f: int, reserve: bool, r: Reply)
{
  Weak(f, reserve, r) && (LastSeat(f, reserve) ==> !r.accepted)
}

// These two total functions witness existence for every valid input.
function Sell(f: int, reserve: bool): (r: Reply)
  requires Valid(f)
  ensures Valid(r.free) && Weak(f, reserve, r) && Strict(f, reserve, r)
{
  if reserve && f > 0 then Reply(true, f - 1)
  else if !reserve && f < 2 then Reply(true, f + 1)
  else Reply(false, f)
}

function KeepOne(f: int, reserve: bool): (r: Reply)
  requires Valid(f)
  ensures Valid(r.free) && Weak(f, reserve, r) && Wrong(f, reserve, r)
{
  if reserve && f > 1 then Reply(true, f - 1)
  else if !reserve && f < 2 then Reply(true, f + 1)
  else Reply(false, f)
}

// Uniqueness quantifies over arbitrary replies, independently of either body.
lemma Unique(f: int, reserve: bool, a: Reply, b: Reply)
  requires Valid(f)
  ensures Strict(f, reserve, a) && Strict(f, reserve, b) ==> a == b
  ensures Wrong(f, reserve, a) && Wrong(f, reserve, b) ==> a == b
{}

// The weak contract admits exactly these choices, including their next states.
lemma Choices(f: int, reserve: bool, r: Reply)
  requires Valid(f)
  ensures Weak(f, reserve, r) <==> (r == Sell(f, reserve) || r == KeepOne(f, reserve))
  ensures (Sell(f, reserve) != KeepOne(f, reserve)) <==> LastSeat(f, reserve)
{}

lemma ReachableDisagreement()
  ensures Sell(2, true) == KeepOne(2, true) == Reply(true, 1)
  ensures Sell(1, true) == Reply(true, 0) && Weak(1, true, Sell(1, true))
  ensures KeepOne(1, true) == Reply(false, 1) && Weak(1, true, KeepOne(1, true))
  ensures !Strict(1, true, KeepOne(1, true))
{}

// Requiring both deterministic rules leaves this reachable input unanswered.
lemma Contradiction(r: Reply)
  ensures !(Strict(1, true, r) && Wrong(1, true, r))
{}
