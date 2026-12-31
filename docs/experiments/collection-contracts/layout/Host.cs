using Study;

string[] input = ["A", "B", "B", "a", "b"];
var values = new Values(input);
var ordered = new Ordered(input);
input[1] = "c";
int byEquality = ValueClient.Match(values, "b");
#if MAJOR
if (!ordered.ContainsKey("b")) throw new InvalidOperationException();
int byOrder = ordered.UpperBound("b") - ordered.LowerBound("b");
#else
int byOrder = OrderClient.Match(ordered, "b");
if (BothClient.Match(values, ordered, "b") != (3, 1)) throw new InvalidOperationException();
#endif
if ((byEquality, byOrder) != (3, 1)) throw new InvalidOperationException();
Console.WriteLine($"equal={byEquality} ordered={byOrder} valueProvider={typeof(Values).Assembly.GetName().Version} orderProvider={typeof(Ordered).Assembly.GetName().Version}");
