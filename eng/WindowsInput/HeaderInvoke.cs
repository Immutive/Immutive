using System.Windows.Automation;

internal static partial class Program
{
    // The UIA client runs on a separate MTA thread. The STA keeps serving both providers.
    // UIA クライアントは別の MTA スレッドで実行し、両 UI の応答を止めない。
    private static void InvokeHeader(System.Drawing.Point screenPoint)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        var work = Task.Run(() =>
        {
            var point = new System.Windows.Point(screenPoint.X, screenPoint.Y);
            var element = AutomationElement.FromPoint(point);
            var path = new List<string>();
            // WPF can return the text inside the header. Only walk the hit element's ancestors.
            for (int depth = 0; depth < 8 && element != null; depth++)
            {
                token.ThrowIfCancellationRequested();
                var current = element.Current;
                if (current.ProcessId != Environment.ProcessId)
                    throw new InvalidOperationException($"Header point {point} belongs to process {current.ProcessId}.");
                var type = current.ControlType;
                string name = current.Name;
                path.Add($"{current.FrameworkId} {type.ProgrammaticName} '{name}'");
                if (type == ControlType.Header || type == ControlType.HeaderItem)
                {
                    string target = string.Join(" > ", path);
                    if (name is not ("Price" or "Price ↑1 Ascending") || !current.IsEnabled ||
                        current.IsOffscreen || !current.BoundingRectangle.Contains(point))
                        throw new InvalidOperationException($"Unexpected header at {point}: {target}, bounds {current.BoundingRectangle}");
                    if (!element.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern) || pattern is not InvokePattern invoke)
                    {
                        string supported = string.Join(", ", element.GetSupportedPatterns().Select(p => p.ProgrammaticName));
                        throw new InvalidOperationException($"No InvokePattern at {point}: {target}, supported [{supported}]");
                    }
                    Console.WriteLine($"UI Automation Invoke at {point}: {target}");
                    token.ThrowIfCancellationRequested();
                    invoke.Invoke();
                    // CheckHeaderInput verifies the resulting order. Some providers accept Invoke but do nothing.
                    return;
                }
                element = TreeWalker.RawViewWalker.GetParent(element);
            }
            throw new InvalidOperationException($"No column header at {point}: {string.Join(" > ", path)}");
        }, token);
        while (!work.IsCompleted)
        {
            if (token.IsCancellationRequested)
                throw new TimeoutException($"UI Automation did not complete at {screenPoint}.");
            Application.DoEvents();
            Thread.Sleep(10);
        }
        work.GetAwaiter().GetResult();
    }
}
