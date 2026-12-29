// Explicit expectations for a few paths. The same fixtures run on each lane.
internal static class Examples
{
    public static bool Pass(Lane lane)
    {
        var cancelled = new Session(lane);
        var a = cancelled.Execute(Input.CancelAck);
        var b = cancelled.Execute(Input.Save);
        var c = cancelled.Execute(Input.Lookup);

        var conflict = new Session(lane);
        var d = conflict.Execute(Input.RaceWrite);
        var e = conflict.Execute(Input.Refresh);
        var f = conflict.Execute(Input.Save);

        return a == new Observed(new(8, 1, 30, true), "Verify", 30, 2, 10,
                   "RentR Read(1,10,8) ReturnR RentW Write(1,1,30,1) Ack Cancel ReturnW") &&
               b == new Observed(new(8, 1, 30, true), "Verify", 30, 2, 10, "") &&
               c == new Observed(new(30, 2, 30, false), "Saved", 30, 2, 10,
                   "Lookup(1,1,30,1)") &&
               d == new Observed(new(8, 1, 30, false), "Conflict", 8, 2, 9,
                   "RentR Read(1,10,8) ReturnR RentW Compete Write(1,1,30,1) ReturnW") &&
               e == new Observed(new(8, 2, 30, false), "Refreshed", 8, 2, 9,
                   "RentR Read(2,9,8) ReturnR") &&
               f == new Observed(new(30, 3, 30, false), "Saved", 30, 3, 9,
                   "RentR Read(2,9,8) ReturnR RentW Write(2,1,30,2) Ack ReturnW");
    }
}
