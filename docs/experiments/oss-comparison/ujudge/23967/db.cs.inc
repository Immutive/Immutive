    [Test]
    public async Task Independent501_UnpublishThenRestoreMultipleAliases()
    {
        var key = PageWithMultipleAliases.Key;
        var language = (await LanguageService.GetDefaultLanguageAsync()).IsoCode;
        var aliases = new[] { "lake", "brook" };
        var page = ContentService.GetById(key)!;
        page.SetValue(Constants.Conventions.Content.UrlAlias, string.Join(",", aliases));
        ContentService.Save(page);

        foreach (var visible in new[] { true, false, true })
        {
            if (visible)
            {
                ContentService.Publish(ContentService.GetById(key)!, ["*"]);
            }
            else
            {
                ContentService.Unpublish(ContentService.GetById(key)!);
            }

            await DocumentUrlAliasService.CreateOrUpdateAliasesAsync(key);
            foreach (var alias in aliases)
            {
                var keys = await DocumentUrlAliasService.GetDocumentKeysByAliasAsync(alias, language);
                Assert.That(keys, Is.EquivalentTo(visible ? new[] { key } : Array.Empty<Guid>()));
            }
        }
    }
