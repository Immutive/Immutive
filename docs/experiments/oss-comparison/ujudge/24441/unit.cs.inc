    [Test]
    public async Task Independent501_MixedBatchWithTwoStaleEntries()
    {
        var valid = SetupQueuedRequest(new Dictionary<string, string>());
        var absent = Guid.NewGuid();
        var stale = new WebhookRequest { WebhookKey = absent, RetryCount = 1, Id = 101 };
        var staleAgain = new WebhookRequest { WebhookKey = absent, RetryCount = MaximumRetries, Id = 102 };
        _webhookService.Setup(x => x.GetAsync(absent)).ReturnsAsync((IWebhook?)null);
        _webhookRequestService.Setup(x => x.GetAllAsync()).ReturnsAsync(new[] { stale, valid, staleAgain });
        await CreateJob().ExecuteAsync();

        Assert.That(_handler.CallCount, Is.EqualTo(1));
        _webhookLogService.Verify(x => x.CreateAsync(It.IsAny<WebhookLog>()), Times.Once);
        foreach (var item in new[] { valid, stale, staleAgain })
        {
            _webhookRequestService.Verify(x => x.DeleteAsync(item), Times.Once);
        }

        _webhookRequestService.Verify(x => x.UpdateAsync(It.IsAny<WebhookRequest>()), Times.Never);
    }
