using System;
using System.Collections.Generic;
using DeskCard;

// Keep one download cache alive across the simulated timer ticks.
internal static class DeskSyncPolling
{
    private static void Main(string[] args)
    {
        var client = new DeskSync(new Uri(args[0]), "sync@example.invalid", "fake-app-password");
        const string empty = "{\"tasks\":[],\"colors\":{},\"statuses\":{}}";
        string snapshot = null, document = null;
        Dictionary<string, long> verified = null;
        bool restart = args.Length > 3;
        int rounds = int.Parse(args[2]);
        for (int i = 0; i < rounds; i++)
        {
            if (restart) client = new DeskSync(new Uri(args[0]), "sync@example.invalid", "fake-app-password");
            var result = client.Pull(snapshot ?? empty, snapshot, document, args[1], true, verified);
            if (i < 5 && result.NeedsPublish) throw new Exception("Spurious upload after restart");
            if (i >= 5 && !result.NeedsPublish) throw new Exception("Lost pending upload");
            if (restart) verified = result.VerifiedFiles;
            snapshot = result.Snapshot;
            document = result.Document;
            Console.WriteLine(snapshot);
        }
    }
}
