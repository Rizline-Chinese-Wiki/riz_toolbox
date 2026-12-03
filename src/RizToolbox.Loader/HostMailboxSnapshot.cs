namespace RizToolbox.Loader;

internal static class HostMailboxSnapshot
{
    internal static void Publish(string temporary, string target)
    {
        // Move with overwrite can fail on Windows even when the reader shares delete.
        // Replace preserves the previous complete snapshot for that reader.
        if (File.Exists(target))
            File.Replace(temporary, target, destinationBackupFileName: null);
        else
            File.Move(temporary, target);
    }
}
