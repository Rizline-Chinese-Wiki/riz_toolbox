using RizToolbox.Installation;
using static RizToolbox.Installation.Files;

internal static class RuntimeDirectoryChecks
{
    public static void Run(DirectoryInfo tests, Action<bool, string> check)
    {
        const string first = "dotnet/a.dll", second = "dotnet/b.dll";
        string? Read(string root, string file)
        {
            var path = Under(root, file);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        static void Stage(Transaction tx)
        {
            foreach (var file in new[] { first, second })
            {
                var staged = tx.Stage(file);
                File.WriteAllText(staged, file);
                tx.Set(file, null, Hash(staged));
            }
        }

        var fresh = tests.CreateSubdirectory("runtime fresh").FullName;
        var seen = new List<int>();
        using (var tx = new Transaction(fresh, n =>
        {
            seen.Add(n);
            if (n == 1)
                check(Read(fresh, second) == second, "new runtime visible together at first file verification");
        }))
        {
            Stage(tx);
            tx.Commit();
        }
        check(seen.SequenceEqual([1, 2]) && Read(fresh, first) == first && !File.Exists(Under(fresh, Transaction.Journal)),
            "runtime directory publication retains each verification and clears journal");

        var interrupted = tests.CreateSubdirectory("runtime interrupted").FullName;
        bool injected = false;
        using (var tx = new Transaction(interrupted, _ =>
        {
            injected = Read(interrupted, first) == first && Read(interrupted, second) == second;
            throw new IOException("simulated failure immediately after runtime rename");
        }))
        {
            Stage(tx);
            try { tx.Commit(); }
            catch (IOException) when (injected) { }
        }
        check(injected && Read(interrupted, first) == null && Read(interrupted, second) == null &&
              !File.Exists(Under(interrupted, Transaction.Journal)), "interrupted runtime publication rolls back every file");

        // Recreate the on-disk state after a rename without running Commit's exception handler.
        foreach (var modified in new[] { false, true })
        {
            var root = tests.CreateSubdirectory(modified ? "runtime recovery conflict" : "runtime recovery").FullName;
            var id = Guid.NewGuid().ToString("N");
            var work = WorkRoot + "work/" + id;
            var staged = Under(root, work + "/new/dotnet");
            Directory.CreateDirectory(staged);
            var changes = new List<Change>();
            foreach (var file in new[] { first, second })
            {
                var path = Under(root, work + "/new/" + file);
                File.WriteAllText(path, file);
                changes.Add(new(file, null, Hash(path)));
            }
            var journal = Under(root, Transaction.Journal);
            Save(journal, new Pending(id, changes.ToArray()));
            Directory.Move(staged, Under(root, "dotnet"));
            const string unrelated = "dotnet/unrelated.txt";
            File.WriteAllText(Under(root, unrelated), "keep");

            if (modified)
            {
                // The first entry is rolled back last. A conflict must stop the entire rollback.
                var journalHash = Hash(journal);
                File.WriteAllText(Under(root, first), "external");
                bool blocked = false;
                try { Transaction.Recover(root); }
                catch (InvalidDataException) { blocked = true; }
                check(blocked && Read(root, first) == "external" && Read(root, second) == second &&
                      Read(root, unrelated) == "keep" && Hash(journal) == journalHash && Directory.Exists(Under(root, work)),
                    "runtime recovery conflict preserves every file, journal and work directory");
                File.WriteAllText(Under(root, first), first);
            }

            Transaction.Recover(root);
            Transaction.Recover(root);
            check(Read(root, first) == null && Read(root, second) == null && Read(root, unrelated) == "keep" &&
                  !File.Exists(journal) && !Directory.Exists(Under(root, work)),
                modified ? "runtime recovery resumes after conflict resolution and can be repeated" :
                           "runtime recovery after restart removes only published files and can be repeated");
        }

        foreach (var existing in new[] { true, false })
        {
            var root = tests.CreateSubdirectory(existing ? "runtime existing" : "runtime extra").FullName;
            var extra = Under(root, "dotnet/unrelated.txt");
            if (existing)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(extra)!);
                File.WriteAllText(extra, "keep");
            }
            bool separate = false;
            using var tx = new Transaction(root, n => { if (n == 1) separate = !File.Exists(Under(root, second)); });
            Stage(tx);
            if (!existing) File.WriteAllText(tx.Stage("dotnet/unrelated.txt"), "never publish");
            tx.Commit();
            check(separate && Read(root, first) == first && Read(root, second) == second &&
                  Read(root, "dotnet/unrelated.txt") == (existing ? "keep" : null),
                existing ? "existing runtime keeps unrelated files" : "unlisted staging files never enter runtime");
        }
    }
}
