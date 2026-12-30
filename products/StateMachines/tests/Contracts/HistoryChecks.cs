using Immutive.StateMachines;

internal static class HistoryChecks
{
    internal static void Run()
    {
        // A separate undo stack and redo stack model the reachable values. Explore
        // every prefix, including repeated values, invalid moves and abandoned forks.
        int prefixes = 0;
        for (int limit = 0; limit <= 3; limit++)
            Visit(new History<int>(0, limit), limit, [], 0, [], 0, 8);
        Console.WriteLine($"Edit histories matched the two-stack model at {prefixes} prefixes.");

        void Visit(History<int> actual, int limit, int[] back, int value, int[] ahead, long revision, int left)
        {
            prefixes++;
            Check();
            if (left == 0) return;
            foreach (int next in new[] { 0, 1 })
                Visit(actual.Record(next), limit, [.. back.Prepend(value).Take(limit)], next, [], revision + 1, left - 1);

            var undo = actual.Move(-1);
            var redo = actual.Move(1);
            if ((undo == null) != (back.Length == 0) || (redo == null) != (ahead.Length == 0))
                throw new Exception("Wrong movement boundary");
            if (undo != null) Visit(undo, limit, back[1..], back[0], [value, .. ahead], revision + 1, left - 1);
            if (redo != null) Visit(redo, limit, [value, .. back], ahead[0], ahead[1..], revision + 1, left - 1);
            Check();

            void Check()
            {
                if (actual.Current != value || actual.CanUndo != (back.Length > 0) ||
                    actual.CanRedo != (ahead.Length > 0) || actual.Revision != revision)
                    throw new Exception("A candidate changed the wrong snapshot");
            }
        }
    }
}
