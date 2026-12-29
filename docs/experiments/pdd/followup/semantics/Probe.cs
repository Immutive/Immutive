using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;

var methods = new[] { typeof(Quota), typeof(Price), typeof(Reuse) }
    .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
    .ToDictionary(m => m.Name);
if (args is ["metadata"])
{
    var code = methods.ToDictionary(item => item.Key, item =>
    {
        var method = item.Value;
        var body = method.GetMethodBody()!;
        if (!method.GetCustomAttributesData().Any(a =>
            a.AttributeType.FullName == "Immutive.Purity.PureAttribute")) throw new Exception(method.Name);
        if (body.ExceptionHandlingClauses.Count != 0 || body.LocalVariables.Count != 0 ||
            method.GetParameters().Any(p => p.ParameterType != typeof(int)) ||
            !(method.ReturnType == typeof(int) || method.ReturnType == typeof(bool)))
            throw new NotSupportedException(method.Name);
        return new { il = Convert.ToHexString(body.GetILAsByteArray()!),
            arity = method.GetParameters().Length, logical = method.ReturnType == typeof(bool),
            initializer = method.DeclaringType!.TypeInitializer is not null };
    });
    Console.WriteLine(JsonSerializer.Serialize(new { code, snapshots = Capture(), slices = Writes() }));
    return;
}
if (args is not ["run"]) throw new ArgumentException("metadata | run");
var cases = JsonSerializer.Deserialize<int[][]>(Console.In.ReadToEnd())!;
var results = cases.Select(row => methods.ToDictionary(item => item.Key, item =>
{
    object[] inputs = row.Take(item.Value.GetParameters().Length).Cast<object>().ToArray();
    try { return item.Value.Invoke(null, inputs)!; }
    catch (TargetInvocationException ex) when (ex.InnerException is OverflowException or DivideByZeroException)
    { return ex.InnerException.GetType().Name; }
}));
Console.WriteLine(JsonSerializer.Serialize(results));

static object Capture()
{
    int[] input = [7];
    var log = new Log([new Sample(input)]);
    var cloned = new Log([new Sample([.. input])]);
    var window = new Window(Array.AsReadOnly(input));
    var copied = new Window(Array.AsReadOnly(input.ToArray()));
    var trusted = new Imported([new VendorSample(input)]);
    var trustedCopy = new Imported([new VendorSample(input.ToArray())]);
    var deep = new Frozen(ImmutableArray.CreateRange(input));

    // Each action reads the original object through its public members.
    int[] Read() => [log.Rows[0].Data[0], cloned.Rows[0].Data[0],
        window.Data[0], copied.Data[0], trusted.Rows[0].Data[0],
        trustedCopy.Rows[0].Data[0], deep.Data[0]];
    var initial = Read();
    input[0] = 13;
    var reused = Read();
    cloned.Rows[0].Data[0] = 21;
    trustedCopy.Rows[0].Data[0] = 21;
    var published = Read();
    var assumption = typeof(VendorSample).GetCustomAttributesData().Any(a =>
        a.AttributeType.FullName == "Immutive.Immutability.AssumeImmutableAttribute");
    return new { assumption, initial, reused, published,
        wrapperSameObject = ReferenceEquals(input, window.Data) };
}

static IEnumerable<object> Writes()
{
    // No write through Window.Data. The original input owner retains a writable buffer.
    const int size = 8;
    for (int start = 0; start < size; start++)
    for (int length = 1; length <= size - start; length++)
    for (int write = 0; write < size; write++)
    {
        int[] input = [.. Enumerable.Range(0, size)];
        var window = new Window(new ArraySegment<int>(input, start, length));
        int[] before = [.. window.Data];
        input[write] = 42;
        yield return new { start, length, write, unchanged = before.SequenceEqual(window.Data),
            separate = Reuse.Separate(start, length, write), wrong = Reuse.WrongEdge(start, length, write) };
    }
}
