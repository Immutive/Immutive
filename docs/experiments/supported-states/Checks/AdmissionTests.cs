namespace Supported;

internal static class AdmissionTests
{
    public static void Run()
    {
        foreach (var policy in Enum.GetValues<Admission>())
        {
            Check(policy, Guarantee.Keyed);
            Check(policy, Guarantee.None);
        }
    }

    private static void Check(Admission policy, Guarantee guarantee)
    {
        // One caller serializes admission to two physically separate stations.
        var job = Fixtures.Device;
        bool keyed = guarantee == Guarantee.Keyed;
        var ports = new MemoryPort<Device.Station, Device.Release, Device.Dispense>[] { new(keyed), new(keyed) };
        var lanes = new Lane<Device.Station, Device.Release, Device.Dispense>[2];

        void Start(int slot, bool expected)
        {
            bool allowed = Protocol.CanStart([lanes[0].Phase, lanes[1].Phase], slot, policy);
            if (allowed)
            {
                var error = lanes[slot].Accept(ref ports[slot], slot + 1, job.Initial, job.Input, job.Decide, guarantee);
                if (error != null) throw new InvalidOperationException(error);
            }
            if (allowed != expected || ports[slot].Writes != 0 ||
                ports[slot].Saved.Stage != (expected ? Stage.Ready : Stage.Idle))
                throw new InvalidOperationException($"Unexpected {policy} admission at slot {slot}");
        }

        bool parallel = policy == Admission.Parallel;
        int first = policy == Admission.Serial ? 1 : 0; // Serial permits either order.
        int second = 1 - first;
        if (policy == Admission.Ordered) Start(1, false);
        Start(first, true);
        Start(second, parallel);
        lanes[first].Step(ref ports[first]); // Arm.
        lanes[first].Step(ref ports[first]); // Apply, then lose power before commit.

        lanes[0] = new(ports[0].Saved);
        lanes[1] = new(ports[1].Saved);
        if (!parallel) Start(second, false);
        if (lanes[first].Run(ref ports[first]) != (keyed ? Phase.Done : Phase.Review)
            || ports[first].Writes != 1)
            throw new InvalidOperationException("Lost or repeated first action");

        lanes[first] = new(ports[first].Saved); // Review must still block after another restart.
        if (!parallel) Start(second, keyed);
        if ((parallel || keyed) && (lanes[second].Run(ref ports[second]) != Phase.Done || ports[second].Writes != 1))
            throw new InvalidOperationException("Second action failed");
    }
}
