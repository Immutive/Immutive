// Added workload. Run only on the old application.
int row = 1457 * 23;
if (!Adjacent.TryCreate(row + 18, out _, out _) ||
    !Distant.TryCreate(row + 18, out _, out _) ||
    !Other.Distant.TryCreate(row + 4, out _, out _) ||
    !Transfer.TryCreate(From: row + 4, To: row + 18, result: out _, violations: out _))
    throw new Exception("Unexpected baseline");

// Follow-up check for a nullable range.
if (!Optional.TryCreate(null, row + 18, out _, out _))
    throw new Exception("Unexpected nullable baseline");
