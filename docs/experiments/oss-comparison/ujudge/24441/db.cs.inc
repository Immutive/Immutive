    [Test]
    public async Task Independent501_DeletionIsScopedAndRepeatable()
    {
        var queue = GetRequiredService<IWebhookRequestService>();
        const string eventName = Constants.WebhookEvents.Aliases.ContentPublish;
        var endpoint = new Webhook("https://example.invalid/callback", false, events: [eventName]);
        var created = await WebhookService.CreateAsync(endpoint);
        var key = created.Result.Key;
        var pending = await queue.CreateAsync(key, eventName, null);
        Assert.That((await WebhookService.DeleteAsync(Guid.NewGuid())).Success, Is.False);
        Assert.That((await queue.GetAllAsync()).Select(item => item.Id), Does.Contain(pending.Id));

        Assert.That((await WebhookService.DeleteAsync(key)).Success, Is.True);
        Assert.That((await WebhookService.DeleteAsync(key)).Success, Is.False);
        Assert.That((await queue.GetAllAsync()).Select(item => item.Id), Does.Not.Contain(pending.Id));
    }
