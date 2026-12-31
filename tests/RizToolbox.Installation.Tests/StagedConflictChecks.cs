using RizToolbox.Installation;
using static RizToolbox.Installation.Files;

internal static class StagedConflictChecks
{
    private const string First = Backup + "data/doorstop_config.ini";
    private const string Target = "dotnet/a.dll";
    private const string Other = "dotnet/b.dll";

    private static void Write(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
    }

    private static string Stage(Transaction tx, string path, string? before = null)
    {
        var staged = tx.Stage(path);
        Write(staged, path);
        tx.Set(path, before, Hash(staged));
        return staged;
    }

    public static void Run(DirectoryInfo tests, Action<bool, string> check)
    {
        foreach (var replace in new[] { false, true })
        foreach (var published in new[] { false, true })
        {
            var scenario = (replace ? "replace" : "add") +
                (published ? " with recreated stage" : " with matching concurrent write");
            var root = tests.CreateSubdirectory(scenario).FullName;
            var target = Under(root, Target);
            var other = Under(root, Other);
            var first = Under(root, First);
            var journal = Under(root, Transaction.Journal);
            if (replace) Write(target, "original");
            var before = Hash(target);
            string staged = "";
            bool injected = false, blocked = false;
            using (var tx = new Transaction(root, n =>
            {
                if (n != 1) return;
                if (published)
                {
                    // The installer really moved the payload. Recreate its consumed source.
                    injected = !File.Exists(staged) && File.ReadAllText(target) == Target;
                    Write(staged, Target);
                    throw new IOException("fault after publication");
                }

                // The backup is committed first. Another writer supplies exactly the
                // expected bytes before the installer reaches the runtime.
                injected = File.Exists(first) && File.Exists(staged) && Hash(target) == before;
                Write(target, Target);
            }))
            {
                if (!published) Stage(tx, First);
                staged = Stage(tx, Target, before);
                Stage(tx, Other);
                try { tx.Commit(); }
                catch (AggregateException error) when (error.InnerExceptions.Count == 2 &&
                    error.InnerExceptions[1] is InvalidDataException) { blocked = true; }
                catch (Exception error) when (error is InvalidDataException or IOException) { }
            }

            check(injected && File.Exists(target) && File.ReadAllText(target) == Target &&
                  File.Exists(staged) && File.ReadAllText(staged) == Target && blocked && File.Exists(journal) &&
                  File.Exists(first) == !published && File.Exists(other) == (published && !replace),
                scenario + " preserves both copies and the interrupted transaction");
            var work = WorkRoot + "work/" + Read<Pending>(journal).Id;
            if (replace)
                check(Hash(Under(root, work + "/old/" + Target)) == before, scenario + " keeps the original backup");

            // Only the fixture knows which copy was supplied externally.
            if (published) File.Delete(staged);
            else if (replace) Write(target, "original");
            else File.Delete(target);
            Transaction.Recover(root);
            check(Hash(target) == before && !File.Exists(first) && !File.Exists(other) &&
                  !File.Exists(journal) && !Directory.Exists(Under(root, work)),
                scenario + " resumes rollback after the conflict is resolved");
        }
    }
}
