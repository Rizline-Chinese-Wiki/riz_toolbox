namespace RizToolbox.Loader;

internal static class HostMailboxSnapshot
{
    // Only the completed file is retried, never a command or a capture.
    // A Windows reader without delete sharing can briefly block Replace.
    internal static async Task PublishAsync(string temporary, string target)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                // Replace preserves the previous complete snapshot for existing
                // delete-sharing readers. Never truncate or unlink the target.
                if (File.Exists(target))
                    File.Replace(temporary, target, destinationBackupFileName: null);
                else
                    File.Move(temporary, target);
                return;
            }
            catch (IOException error) when (OperatingSystem.IsWindows()
                && error.HResult == unchecked((int)0x80070020) && attempt < 5 && File.Exists(temporary))
            {
                // Bounded to 310 ms of backoff on the existing background writer.
                await Task.Delay(10 << attempt).ConfigureAwait(false);
            }
        }
    }
}
