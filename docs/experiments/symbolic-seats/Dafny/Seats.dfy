// An independent Dafny model. Integers are mathematical, with signed
// Int32 bounds and a modular specification for the revision counter.
datatype State = State(free: int, revision: int)

predicate Valid(s: State)
{
  0 <= s.free <= 2 && -2147483648 <= s.revision <= 2147483647
}

predicate FollowsRequest(s: State, reserve: bool, t: State, ok: bool)
{
  var requested := s.free + (if reserve then -1 else 1);
  (ok <==> 0 <= requested <= 2) &&
  t.free == (if ok then requested else s.free)
}

predicate Transition(s: State, reserve: bool, t: State, ok: bool)
{
  Valid(t)
  && (t.revision - s.revision - 1) % 4294967296 == 0
  && FollowsRequest(s, reserve, t, ok)
}

method Step(s: State, reserve: bool) returns (t: State, ok: bool)
  requires Valid(s)
  ensures Transition(s, reserve, t, ok)
{
  ok := if reserve then s.free > 0 else s.free < 2;
  var free := if !ok then s.free else if reserve then s.free - 1 else s.free + 1;
  var revision := if s.revision == 2147483647 then -2147483648 else s.revision + 1;
  t := State(free, revision);
}

// No limit on the length of a finite history. Every intermediate reply and
// state must satisfy the transition contract, starting at two free seats.
method Run(commands: seq<bool>) returns (states: seq<State>, replies: seq<bool>)
  ensures |states| == |commands| + 1 && |replies| == |commands|
  ensures states[0] == State(2, 0)
  ensures forall j | 0 <= j < |commands| ::
    Transition(states[j], commands[j], states[j+1], replies[j])
{
  states := [State(2, 0)];
  replies := [];
  var i := 0;
  while i < |commands|
    invariant 0 <= i <= |commands|
    invariant |states| == i + 1 && |replies| == i
    invariant states[0] == State(2, 0) && Valid(states[i])
    invariant forall j | 0 <= j < i ::
      Transition(states[j], commands[j], states[j+1], replies[j])
    decreases |commands| - i
  {
    var t, ok := Step(states[i], commands[i]);
    states := states + [t];
    replies := replies + [ok];
    i := i + 1;
  }
}
