using Microsoft.CodeAnalysis;

[Generator]
public sealed class ProtocolGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterPostInitializationOutput(static output =>
        {
            // Declaration order also assigns the bits used by Flow.Next.
            Op[] operations = [new("Sound"), new("Picture"), new("GoLive", "Sound", "Picture")];
            output.AddSource("Flow.g.cs", Emit.Api(operations, Layout.Chains, "global::Ticket").Source);
        });
}
