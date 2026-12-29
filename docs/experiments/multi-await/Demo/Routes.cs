using Shared = Driver<Intent, Snapshot, Change, Receipt, Verdict, Reader, Writer>;

internal enum Variant { Hand, Shared, Derived }
internal enum Mode { Sync, Inline, Read, Both, All }

internal static class Routes
{
    public static Verdict Sync(Variant variant, Editor editor, Store store, CancellationToken token) =>
        variant switch
        {
            Variant.Hand => Hand.Save(editor, store, token),
            Variant.Shared => Shared.Run(editor, store, token),
            Variant.Derived => Workflow.Save(editor, store, token),
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        };

    public static ValueTask<Verdict> Async(Variant variant, Editor editor, Store store, CancellationToken token) =>
        variant switch
        {
            Variant.Hand => Hand.SaveAsync(editor, store, token),
            Variant.Shared => Shared.RunAsync(editor, store, token),
            Variant.Derived => Workflow.SaveAsync(editor, store, token),
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        };
}
