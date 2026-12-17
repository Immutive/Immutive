using System.Runtime.CompilerServices;
using Immutive.StructuralView;

namespace CombinationTests;

internal static class CombinationLifetime
{
    private sealed record Summary(int Total);
    private sealed class MissingAmount : Exception;

    internal static void Check(StructureSchema<Catalog> source)
    {
        int attempts = 0;
        var summary = StructureSchema.Define<Summary>("summary", b =>
        {
            b.Scalar("Total", x => x.Total);
            b.Scalar("Double", x => x.Total * 2);
        });
        var extended = source.Extend(summary, input =>
        {
            Interlocked.Increment(ref attempts);
            return new Summary(input.Items!.Single().Amount ?? throw new MissingAmount());
        }, out var fields);
        var report = extended.Select(fields.Get(summary.GetField<int>("Total")),
            fields.Get(summary.GetField<int>("Double")));

        var missing = new Catalog([new(1, null)]);
        var absent = report.Read(missing);
        var first = report.Read(new([new(1, 2)]));
        var failed = report.CompareTrees(absent, first);
        Require(attempts == 0);

        // 変換時に毎回異なる例外を作る。同じ評価に対してはどの入口からも同じ例外が届く。
        // Each conversion throws a fresh exception. All access paths in one evaluation see the same instance.
        var errors = new Exception[24];
        Parallel.For(0, errors.Length, i =>
        {
            errors[i] = Failure(() =>
            {
                switch (i % 4)
                {
                    case 0: _ = absent.Values.First().Value; break;
                    case 1: _ = absent.ForDisplay(new()).Values.First(); break;
                    case 2: _ = failed.Changes.First(); break;
                    default: _ = failed.Before.Values.First(); break;
                }
            });
        });
        Require(errors.All(e => ReferenceEquals(e, errors[0])));
        Require(first.Values.Select(x => x.Value).SequenceEqual([2, 4]));
        Require(attempts == 2);

        // 同じ入力でも Read を呼び直すと独立した評価になる。以前の成功した評価は再比較に使える。
        // A new Read starts an independent evaluation. A previous success can still be used in a comparison.
        var retry = Failure(() => report.Read(missing).Values.First());
        Require(!ReferenceEquals(retry, errors[0]) && attempts == 3);
        var next = report.Read(new([new(1, 3)]));
        var changed = report.CompareTrees(first, next);
        Parallel.For(0, 24, i =>
        {
            if (i % 3 == 0) Require(changed.After.Values.Select(x => x.Value).SequenceEqual([3, 6]));
            else if (i % 3 == 1) Require(changed.Changes.Count() == 2);
            else Require(changed.ForDisplay(new()).After.Values.Count() == 2);
        });
        Require(attempts == 4);
        Require(ReferenceEquals(Failure(() => failed.Changes.First()), errors[0]));
        Require(attempts == 4);
    }

    private static Exception Failure(Action action)
    {
        try { action(); }
        catch (MissingAmount failure) { return failure; }
        throw new InvalidOperationException("金額を取得できない入力で変換が成功しました。");
    }

    private static void Require(bool condition, [CallerArgumentExpression(nameof(condition))] string? test = null)
    {
        if (!condition) throw new InvalidOperationException(test);
    }
}
