    [TestCase("Connection Timeout=4", 30)]
    [TestCase("Timeout=130", 30)]
    [TestCase("Connect Timeout=4;Command Timeout=30", 30)]
    [TestCase("Command Timeout=30;Connection Timeout=95", 30)]
    [TestCase("Command Timeout=11;Connect Timeout=0", 11)]
    [TestCase("Connect Timeout=11;Command Timeout=0", 0)]
    public void Independent501_CommandDeadline(string options, int expected)
    {
        using var instance = CreateSqlServerDatabase("Server=.;Database=Example;" + options);
        Assert.That(instance.CommandTimeout, Is.Zero);
        Assert.That(instance.EffectiveCommandTimeout, Is.EqualTo(expected));
        instance.CommandTimeout = 17;
        Assert.That(instance.EffectiveCommandTimeout, Is.EqualTo(17));
        instance.CommandTimeout = 0;
        Assert.That(instance.EffectiveCommandTimeout, Is.EqualTo(expected));
    }
