using System.Security.Cryptography;

namespace RizToolbox.Adapter;

internal static class FileHash
{
    private static RetainedImage? _image;

    // The loader already has to verify this exact file before installing the tick.
    // On Windows a retained FileShare.Read handle excludes writers and replacement.
    // Reuse only this one process file. Other files always get a fresh hash.
    internal static RetainedImage RetainGameImage(string path)
    {
        var lease = new RetainedImage(Path.GetFullPath(path));
        if (Interlocked.CompareExchange(ref _image, lease, null) is not null)
        {
            lease.Dispose();
            throw new InvalidOperationException("The game image has already been retained.");
        }
        return lease;
    }

    internal sealed class RetainedImage : IDisposable
    {
        private readonly FileStream _file;
        internal string Fingerprint { get; }
        internal RetainedImage(string path)
        {
            _file = File.OpenRead(path);
            try { Fingerprint = Hash(_file); }
            catch { _file.Dispose(); throw; }
        }
        internal bool Matches(string path) => OperatingSystem.IsWindows()
            && StringComparer.OrdinalIgnoreCase.Equals(_file.Name, Path.GetFullPath(path));
        public void Dispose()
        {
            Interlocked.CompareExchange(ref _image, null, this);
            _file.Dispose();
        }
    }

    internal static string ComputeSha256(string path)
    {
        var image = Volatile.Read(ref _image);
        if (image is not null && image.Matches(path)) return image.Fingerprint;
        using var stream = File.OpenRead(path);
        return Hash(stream);
    }

    private static string Hash(Stream stream)
    {
        using var hash = SHA256.Create();
        return Convert.ToHexString(hash.ComputeHash(stream)).ToLowerInvariant();
    }
}
