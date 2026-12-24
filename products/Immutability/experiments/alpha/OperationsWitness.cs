// Included only in the no-analyzer witness project.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Operations;

internal static class OperationsWitness
{
    [ModuleInitializer]
    internal static void Check()
    {
        string[] hosts = ["primary"];
        var region = new Endpoints(hosts);
        var snapshot = new Deployment(ImmutableDictionary<string, Endpoints>.Empty.Add("east", region));
        var fixedRegion = new FixedEndpoints(ImmutableArray.CreateRange(hosts));
        var fixedSnapshot = new FixedDeployment(ImmutableDictionary<string, FixedEndpoints>.Empty.Add("east", fixedRegion));
        var retry = new RetryPolicy();
        var fixedRetry = new FixedRetryPolicy { Attempts = retry.Attempts };
        hosts[0] = "backup";
        retry.Attempts++;
        if (region.Hosts[0] != "backup" || snapshot.Regions["east"].Hosts[0] != "backup" || retry.Attempts != 3 ||
            fixedRegion.Hosts[0] != "primary" || fixedSnapshot.Regions["east"].Hosts[0] != "primary" || fixedRetry.Attempts != 2)
            throw new Exception("Configuration snapshot behavior changed");

        var tags = new List<string> { "first" };
        var revision = new Revision(Guid.Empty, tags);
        var history = new History(ImmutableStack.Create(revision));
        var fixedRevision = new FixedRevision(revision.Id, tags.ToImmutableList());
        var fixedHistory = new FixedHistory(ImmutableStack.Create(fixedRevision));
        var trail = new AuditTrail();
        var fixedTrail = new FixedAuditTrail();
        tags.Clear();
        trail.Changes[1] = "remove";
        var updated = fixedTrail.Changes.SetItem(1, "remove");
        if (revision.Tags.Count != 0 || history.Undo.Peek().Tags.Count != 0 || trail.Changes[1] != "remove" ||
            fixedRevision.Tags.Count != 1 || fixedHistory.Undo.Peek().Tags.Count != 1 ||
            fixedTrail.Changes[1] != "add" || updated[1] != "remove")
            throw new Exception("History snapshot behavior changed");
    }
}
