using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

// A small, closed expression language for trusted C# fixtures. Validate before
// compiling either delegate, so an unsupported call cannot become an oracle.
internal static class Contract
{
    public static object Define<S, Q, Y, E>(string name, S initial, S[] states, Q[] inputs,
        Y[] replies, E[] effects, Expression<Func<S, Q, bool>> pre,
        Expression<Func<S, Q, S, Y, E, bool>> post)
        where S : struct where Q : struct where Y : struct where E : struct
    {
        Entry[][] domains = [Domain(states), Domain(inputs), Domain(replies), Domain(effects)];
        var start = Domain([initial])[0];
        int index = Array.FindIndex(domains[0], entry => entry.fields.SequenceEqual(start.fields));
        if (index < 0) throw new InvalidDataException($"{name}: initial value outside state domain.");

        object requires = Encode(pre);
        object ensures = Encode(post);
        var allowed = pre.Compile();
        var satisfies = post.Compile();
        var enabled = new List<int[]>();
        var edges = new List<int[]>();

        void Enumerate()
        {
            for (int s = 0; s < states.Length; s++)
            for (int q = 0; q < inputs.Length; q++)
            {
                if (!allowed(states[s], inputs[q])) continue;
                enabled.Add([s, q]);
                for (int n = 0; n < states.Length; n++)
                for (int y = 0; y < replies.Length; y++)
                for (int e = 0; e < effects.Length; e++)
                    if (satisfies(states[s], inputs[q], states[n], replies[y], effects[e]))
                        edges.Add([s, q, n, y, e]);
            }
        }

        Enumerate();
        const int scans = 1000;
        long startTime = Stopwatch.GetTimestamp();
        for (int i = 0; i < scans; i++)
        {
            enabled.Clear();
            edges.Clear();
            Enumerate();
        }
        double micros = Stopwatch.GetElapsedTime(startTime).TotalMicroseconds / scans;
        return new { name, initial = index, domains, pre = requires, post = ensures, enabled, edges, micros };
    }

    private sealed record Entry(string label, Dictionary<string, object> fields);

    private static bool IsEnum32(Type type) => type.IsEnum && Enum.GetUnderlyingType(type) == typeof(int);
    private static bool Scalar(Type type) => type == typeof(int) || type == typeof(bool) || IsEnum32(type);
    private static object Literal(object value) => IsEnum32(value.GetType()) ? Convert.ToInt32(value) : value;

    private static Entry[] Domain<T>(T[] values) where T : struct
    {
        if (values.Length == 0) throw new InvalidDataException($"Empty {typeof(T).Name} domain.");
        var properties = Scalar(typeof(T)) ? null : RecordProperties(typeof(T));
        var entries = new List<Entry>(values.Length);
        foreach (T value in values)
        {
            var fields = properties is null
                ? new Dictionary<string, object> { [""] = Literal(value) }
                : properties.ToDictionary(p => p.Name, p => Literal(p.GetValue(value)!));
            // Domain identity comes from the encoded fields, independent of custom Equals.
            if (entries.Any(entry => entry.fields.SequenceEqual(fields)))
                throw new InvalidDataException($"Duplicate {typeof(T).Name} domain value.");
            entries.Add(new Entry(value.ToString()!, fields));
        }
        return entries.ToArray();
    }

    private static PropertyInfo[] RecordProperties(Type type)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var properties = type.GetProperties(instance);
        var generated = typeof(CompilerGeneratedAttribute);
        if (!type.IsDefined(typeof(IsReadOnlyAttribute)) ||
            type.GetMethod("PrintMembers", instance, [typeof(System.Text.StringBuilder)])?.IsDefined(generated) != true ||
            properties.Length == 0 || type.GetFields(instance).Length != properties.Length ||
            properties.Any(p => !Scalar(p.PropertyType) || p.GetMethod is not { IsPublic: true } getter ||
                !getter.IsDefined(generated) ||
                type.GetField($"<{p.Name}>k__BackingField", instance)?.IsDefined(generated) != true) ||
            !type.GetConstructors().Any(ctor => ctor.GetParameters().Select(p => (p.Name, p.ParameterType))
                .SequenceEqual(properties.Select(p => ((string?)p.Name, p.PropertyType)))))
            throw new InvalidDataException($"Unsupported domain type {type.Name}.");
        return properties;
    }

    private static object Encode(LambdaExpression lambda)
    {
        object Visit(Expression node) => node switch
        {
            ConstantExpression { Value: { } value } when Scalar(node.Type) => Literal(value),
            ParameterExpression p when Scalar(p.Type) => Field(p, ""),
            MemberExpression { Expression: ParameterExpression p, Member: PropertyInfo property }
                when !Scalar(p.Type) && property.DeclaringType == p.Type => Field(p, property.Name),
            UnaryExpression { Method: null, NodeType: ExpressionType.Convert } u
                when IsEnum32(u.Operand.Type) && u.Type == typeof(int) => Visit(u.Operand),
            UnaryExpression { Method: null, NodeType: ExpressionType.Not } u
                when u.Type == typeof(bool) => new object[] { "!", Visit(u.Operand) },
            UnaryExpression { Method: null, NodeType: ExpressionType.Negate } u
                when u.Type == typeof(int) => new object[] { "-", 0, Visit(u.Operand) },
            BinaryExpression { Method: null, IsLifted: false } b
                => new object[] { Operator(b.NodeType), Visit(b.Left), Visit(b.Right) },
            ConditionalExpression c => new object[] { "?:", Visit(c.Test), Visit(c.IfTrue), Visit(c.IfFalse) },
            _ => throw new InvalidDataException($"Unsupported contract expression: {node.NodeType} ({node.Type.Name}).")
        };

        object Field(ParameterExpression parameter, string property)
        {
            int index = lambda.Parameters.IndexOf(parameter);
            if (index < 0) throw new InvalidDataException("Unbound contract parameter.");
            return new object[] { "field", index, property };
        }

        return Visit(lambda.Body);
    }

    private static string Operator(ExpressionType op) => op switch
    {
        ExpressionType.Add => "+",
        ExpressionType.Subtract => "-",
        ExpressionType.Equal => "==",
        ExpressionType.NotEqual => "!=",
        ExpressionType.LessThan => "<",
        ExpressionType.LessThanOrEqual => "<=",
        ExpressionType.GreaterThan => ">",
        ExpressionType.GreaterThanOrEqual => ">=",
        ExpressionType.AndAlso => "&&",
        ExpressionType.OrElse => "||",
        _ => throw new InvalidDataException($"Unsupported contract operator: {op}.")
    };
}
