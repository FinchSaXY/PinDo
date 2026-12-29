using System;
using System.Collections.Generic;
using DeskCard;

// Simulate sync events with either a warm cache or just the previous checkpoint.
internal static class DeskSyncPolling
{
    private static void Main(string[] args)
    {
        DeskSync client = null;
        DateTime now = DateTime.UtcNow;
        const string empty = "{\"tasks\":[],\"colors\":{},\"statuses\":{}}";
        string snapshot = null, document = null;
        Dictionary<string, long> verified = null;
        bool restart = args[3] == "restart";
        int pauseHours = int.Parse(args[4]);
        int rounds = int.Parse(args[2]);
        for (int i = 0; i < rounds; i++)
        {
            if (client == null || restart)
                client = new DeskSync(new Uri(args[0]), "sync@example.invalid", "fake-app-password", () => now);
            var result = client.Pull(snapshot ?? empty, snapshot, document, args[1], true, verified);
            if (i < 5 && result.NeedsPublish) throw new Exception("Spurious upload after restart");
            if (i >= 5 && !result.NeedsPublish) throw new Exception("Lost pending upload");
            if (restart) verified = result.VerifiedFiles;
            snapshot = result.Snapshot;
            document = result.Document;
            Console.WriteLine(snapshot);
            if (i == 0) now = now.AddHours(pauseHours);
        }
    }
}
