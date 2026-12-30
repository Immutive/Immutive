    [TestCase(false)]
    [TestCase(true)]
    public async Task Independent501_RefreshAfterPublicationChanges(bool localOnly)
    {
        var key = Guid.NewGuid();
        var language = CreateMockLanguage(8, "en-US");
        var (service, repository, documents) = CreateServiceWithMocks(languages: new[] { language });
        repository.Setup(x => x.GetAll()).Returns(Array.Empty<PublishedDocumentUrlAlias>());
        await service.InitAsync(false, CancellationToken.None);
        var page = CreateInvariantContentWithAlias(key, "orchid,iris");
        documents.Setup(x => x.GetById(key)).Returns(page);
        foreach (var visible in new[] { true, false, false, true })
        {
            Mock.Get(page).Setup(x => x.Published).Returns(visible);
            if (localOnly)
            {
                await service.UpdateAliasCacheAsync(key);
            }
            else
            {
                await service.CreateOrUpdateAliasesAsync(key);
            }

            foreach (var name in new[] { "orchid", "iris" })
            {
                var matches = await service.GetDocumentKeysByAliasAsync(name, "en-US");
                Assert.That(matches, Is.EquivalentTo(visible ? new[] { key } : Array.Empty<Guid>()));
            }
        }

        if (localOnly)
        {
            repository.Verify(x => x.Save(It.IsAny<IEnumerable<PublishedDocumentUrlAlias>>()), Times.Never);
        }
    }
