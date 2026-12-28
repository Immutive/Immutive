using System.Globalization;

namespace Demo;

// Only the HTTP adapter deals in raw strings. 0 is reserved for an ancestor cell.
internal sealed record Change(int Team, int Job, string Field, string Text);
internal sealed record Request(long Version, Change[] Changes);
internal sealed record Problem(int Team, int Job, string Field, string Message);
internal enum Column { Start, End, Workers, Limit, Close }
internal readonly record struct Cell(int Team, int Job, Column Column)
{
    public static Cell On(RowKey key, Column field) => new(key.Team.Value, key.Job.Value, field);
    public static Cell Limit(int team) => new(team, 0, Column.Limit);
    public static Cell Close => new(0, 0, Column.Close);
    public Problem Report(string message) => new(Team, Job, Column.ToString().ToLowerInvariant(), message);
}

internal sealed class GridDraft(IReadOnlyDictionary<TeamId, RowIndex<JobId, Job>>? indexes = null)
{
    // A JobId is unique inside its team, not across the entire grid.
    private readonly Dictionary<TeamId, UpdateBatch<JobId, Job, JobChanges>> rows = new();
    private readonly Dictionary<TeamId, int> limits = new();
    private readonly HashSet<TeamId> touched = new();
    private readonly HashSet<Cell> unavailable = new();
    private readonly List<Problem> inputErrors = new();
    private readonly Dictionary<RowKey, int> endWithoutStart = new();
    private int? closing;

    public int TeamCount => touched.Count;
    internal HashSet<TeamId>.Enumerator ReadTeams() => touched.GetEnumerator();
    internal int EditCount
    {
        get
        {
            int count = limits.Count;
            foreach (var pair in rows) count += pair.Value.Count;
            return count;
        }
    }
    public bool Touches(TeamId team) => touched.Contains(team);
    public bool ChangesClose => closing.HasValue || unavailable.Contains(Cell.Close);
    public List<Problem> Errors() => new(inputErrors);
    public UpdateBatch<JobId, Job, JobChanges>? Jobs(TeamId team) => rows.GetValueOrDefault(team);
    public JobChanges GetRow(RowKey key) =>
        Jobs(key.Team) is { } batch && batch.TryGet(key.Job, out var edit) ? edit : default;

    public int? Limit(Team team) => unavailable.Contains(Cell.Limit(team.Id)) ? null :
        limits.GetValueOrDefault(new TeamId(team.Id), team.Limit);
    public int? Close(Plan source) => unavailable.Contains(Cell.Close) ? null : closing ?? source.Close;
    public int? Workers(RowKey key, Job job) => unavailable.Contains(Cell.On(key, Column.Workers)) ? null :
        GetRow(key).GetWorkers(job);
    public int? End(RowKey key, Job job)
    {
        if (unavailable.Contains(Cell.On(key, Column.End))) return null;
        return endWithoutStart.TryGetValue(key, out int end) ? end : GetRow(key).GetEnd(job);
    }

    // Typed callers can compose edits directly. SetRow replaces the patch for one JobId.
    public void SetRow(RowKey key, JobChanges changes)
    {
        touched.Add(key.Team);
        if (!rows.TryGetValue(key.Team, out var batch))
        {
            batch = indexes is not null && indexes.TryGetValue(key.Team, out var index)
                ? index.CreateBatch<JobChanges>()
                : new UpdateBatch<JobId, Job, JobChanges>(Identify);
            rows.Add(key.Team, batch);
        }
        batch.Set(key.Job, changes);
    }

    public void SetLimit(TeamId team, int limit)
    {
        touched.Add(team);
        limits[team] = limit;
    }

    public void SetClose(int value) => closing = value;

    internal static JobId Identify(Job job) => new(job.Id);

    // Each request contains the complete current draft. Decode all inputs first so a
    // malformed time blocks its pair regardless of which field arrived first.
    public static GridDraft Read(Change[] changes, IReadOnlyDictionary<TeamId, RowIndex<JobId, Job>>? indexes = null)
    {
        var draft = new GridDraft(indexes);
        var decoded = new Dictionary<Cell, int?>();
        foreach (var change in changes)
        {
            if (change is null) throw new ArgumentException("入力の形式が正しくありません。");
            var (team, job, field, text) = change;
            var key = new RowKey(new(team), new(job));
            var cell = (team, job, field) switch
            {
                (0, 0, "close") => Cell.Close,
                (>0, 0, "limit") => Cell.Limit(team),
                (>0, >0, "start") => Cell.On(key, Column.Start),
                (>0, >0, "end") => Cell.On(key, Column.End),
                (>0, >0, "workers") => Cell.On(key, Column.Workers),
                _ => throw new ArgumentException("編集できない欄です。")
            };
            bool parsed = int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value);
            if (!decoded.TryAdd(cell, parsed ? value : null))
                throw new ArgumentException("同じ入力欄が重複しています。");
            if (parsed) continue;
            if (team != 0) draft.touched.Add(key.Team);
            draft.unavailable.Add(cell);
            draft.inputErrors.Add(cell.Report("整数を入力してください。"));
        }

        foreach (var (cell, parsed) in decoded)
        {
            if (parsed is not int value) continue;
            var key = new RowKey(new(cell.Team), new(cell.Job));
            if (cell.Column == Column.Close) { draft.SetClose(value); continue; }
            if (cell.Column == Column.Limit) { draft.SetLimit(key.Team, value); continue; }
            var patch = draft.GetRow(key);
            switch (cell.Column)
            {
                case Column.Start:
                    if (draft.unavailable.Contains(Cell.On(key, Column.End))) continue;
                    patch.SetStart(value);
                    break;
                case Column.End:
                    if (draft.unavailable.Contains(Cell.On(key, Column.Start)))
                    {
                        // The plan's closing rule can still use this End. Do not pair
                        // it with the old Start to validate an incomplete window.
                        draft.endWithoutStart.Add(key, value);
                        continue;
                    }
                    patch.SetEnd(value);
                    break;
                case Column.Workers:
                    patch.SetWorkers(value);
                    break;
            }
            draft.SetRow(key, patch);
        }
        return draft;
    }
}
