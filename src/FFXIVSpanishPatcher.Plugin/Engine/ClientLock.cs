using System.Diagnostics;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>Lets one game client at a time write files that every client on the computer shares.</summary>
internal static class ClientLock
{
    /// <summary>
    /// Blocks until the other client is done; past <paramref name="wait"/> it throws the <see cref="IOException"/>
    /// of the file in use. The system frees it if the client that holds it dies. The empty file stays: deleting
    /// it could let two in.
    /// </summary>
    public static FileStream Take(string path, TimeSpan wait, CancellationToken cancellation)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (Stopwatch.GetElapsedTime(started) < wait)
            {
                cancellation.WaitHandle.WaitOne(250);
            }
        }
    }
}
