internal static class Execution
{
    public const string Cases = """

        [Internable]
        public sealed partial record Sample(string Name, int Rank)
        {
            private static string First(string s) => Probes.First(s);
            private static int Second(int n) => Probes.Second(n);

            [InterningFactory]
            public static Sample Create(string raw, int rank)
            {
                return new Sample(First(raw), Second(rank));
            }
        }

        [Internable]
        public sealed partial record Pair(Tag Left, Tag Right);

        public static class Probes
        {
            private static string log = "";
            private static int mode;
            private static readonly System.Exception Error = new System.ApplicationException();

            public static string First(string input)
            {
                log += "1";
                if (mode == 1) throw Error;
                return input.Trim();
            }

            public static int Second(int input)
            {
                log += "2";
                return mode switch { 2 => throw Error, 3 => input + 1, _ => input };
            }

            private static void Check(bool ok, string name)
            {
                if (!ok) throw new System.Exception(name);
                System.Console.WriteLine("PASS " + name);
            }

            public static void Run()
            {
                var c = InterningContext.CreateStrong();
                var a = Sample.CreateInterned(c, " x ", 10);
                var b = Sample.CreateInterned(c, "x", 10);
                Check(log == "1212" && object.ReferenceEquals(a, b) &&
                    !object.ReferenceEquals(Sample.Create("x", 10), a), "EvaluationOrder_Once_Miss_Hit_Normalized");
                foreach (int failure in new[] { 1, 2 })
                {
                    mode = failure;
                    log = "";
                    try { Sample.CreateInterned(c, "x", 10); throw new System.Exception(); }
                    catch (System.Exception ex) when (object.ReferenceEquals(ex, Error)) { }
                    Check(log == (mode == 1 ? "1" : "12") && c.Inspect<Sample>().Entries == 1,
                        "ThrowOnHit" + failure);
                }
                mode = 3;
                var changed = Sample.CreateInterned(c, "x", 10);
                Check(changed.Rank == 11 && !object.ReferenceEquals(changed, a), "ChangedPrepare");
                var left = Tag.Create("a", 1);
                var right = Tag.Create("a", 1);
                var original = new Pair(left, right);
                var pair = c.Intern(original);
                Check(object.ReferenceEquals(pair.Left, pair.Right) &&
                    object.ReferenceEquals(pair, Pair.CreateInterned(c, right, left)) &&
                    !object.ReferenceEquals(original.Left, original.Right), "RecursiveNormalization");
                var other = InterningContext.CreateWeak();
                var local = Tag.CreateInterned(other, "a", 1);
                Check(!object.ReferenceEquals(local, pair.Left) &&
                    object.ReferenceEquals(other.Intern(pair).Right, local), "ForeignChild");
                var theme = Theme.Create("t", 1);
                var scoped = Theme.Create(c, "t", 1);
                Check(object.ReferenceEquals(theme, scoped.With(rank: 1)) &&
                    !object.ReferenceEquals(scoped, theme) &&
                    object.ReferenceEquals(scoped, scoped.With(c, rank: 2).With(c, rank: 1)), "ExplicitAndDefaultWith");
                var x = Layout.Create(theme, 1);
                Check(object.ReferenceEquals(x, Layout.Create(scoped, 1)) &&
                    object.ReferenceEquals(x.Theme, theme), "SharedDefaultWeak");
                Check(!object.ReferenceEquals(Tag.CreateInterned(c, "A", 1), pair.Left), "Ordinal");
                var empty = c.Intern(new Tag(null!, 1));
                Check(!object.ReferenceEquals(empty, Tag.CreateInterned(c, "", 1)), "NullVsEmpty");
                for (int i = 0; i < 500; i++)
                {
                    _ = Tag.CreateInterned(c, "a", 1);
                    _ = Theme.Create(c, "t", 1);
                    _ = Theme.Create("t", 1);
                }
                long before = System.GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 1000; i++)
                {
                    if (!object.ReferenceEquals(pair.Left, Tag.CreateInterned(c, "a", 1)) ||
                        !object.ReferenceEquals(scoped, Theme.Create(c, "t", 1)) ||
                        !object.ReferenceEquals(theme, Theme.Create("t", 1)))
                        throw new System.Exception();
                }
                long bytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
                Check(bytes == 0, "WarmedHits_3000_" + bytes + "B");
                System.GC.KeepAlive(theme);
            }
        }
        """;
}
