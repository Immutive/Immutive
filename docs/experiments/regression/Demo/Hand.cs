// Independent expectations from the order and store rules. No calls into discovery.
internal static class Hand
{
    public static void Run(Lane lane)
    {
        var race = new Session(lane);
        Assert.Step(race, 1, 1, Input.RaceWrite, new(new(8, 1, 30, false), "Conflict", 8, 2, 9,
            "RentR Read(1,10,8) ReturnR RentW Compete Write(1,1,30,1) ReturnW"));

        var recover = new Session(lane);
        Assert.Step(recover, 2, 1, Input.LoseAck, new(new(8, 1, 30, true), "Verify", 30, 2, 10,
            "RentR Read(1,10,8) ReturnR RentW Write(1,1,30,1) Ack Lose ReturnW"));
        Assert.Step(recover, 2, 2, Input.Edit, new(new(8, 1, 12, true), "Edited", 30, 2, 10, ""));
        Assert.Step(recover, 2, 3, Input.Lookup, new(new(30, 2, 12, false), "Saved", 30, 2, 10,
            "Lookup(1,1,30,1)"));
        Assert.Step(recover, 2, 4, Input.CancelAck, new(new(30, 2, 12, true), "Verify", 12, 3, 10,
            "RentR Read(2,10,30) ReturnR RentW Write(2,2,12,2) Ack Cancel ReturnW"));
    }
}
