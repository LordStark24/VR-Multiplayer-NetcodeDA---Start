using System;
using System.IO;
using System.Threading;

namespace QFS
{
    internal static class PersistenceIO
    {
        // On Windows another process (Unity's import after a Refresh, a virus scanner) can hold the old file for a
        // moment, and File.Replace then fails with "Unable to remove the file to be replaced". A short wait nearly always
        // clears it.
        private const int ReplaceAttempts = 5;
        private const int FirstRetryDelayMilliseconds = 20;

        public static void WriteAtomic(string path, string contents)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var tmp = path + ".tmp";
            File.WriteAllText(tmp, contents);

            ReplaceOrMove(tmp, path);
            WebGLFilesystem.Sync();
        }

        private static void ReplaceOrMove(string source, string destination)
        {
            try
            {
                if (File.Exists(destination))
                    ReplaceWithRetry(source, destination);
                else
                    File.Move(source, destination);
            }
            catch (PlatformNotSupportedException)
            {
                DeleteAndMove(source, destination);
            }
        }

        // Replace is atomic: the old file stays whole until the new one takes its place. After the retries, delete and
        // move is the last resort; the new contents stay in the source file until the move has worked, so nothing is lost.
        private static void ReplaceWithRetry(string source, string destination)
        {
            for (int attempt = 1; attempt <= ReplaceAttempts; attempt++)
            {
                try
                {
                    File.Replace(source, destination, null);
                    return;
                }
                catch (Exception failure) when (failure is IOException || failure is UnauthorizedAccessException)
                {
                    if (attempt == ReplaceAttempts)
                        break;
                    Thread.Sleep(FirstRetryDelayMilliseconds * attempt);
                }
            }
            DeleteAndMove(source, destination);
        }

        private static void DeleteAndMove(string source, string destination)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    if (File.Exists(destination))
                        File.Delete(destination);
                    File.Move(source, destination);
                    return;
                }
                catch (Exception failure) when (failure is IOException || failure is UnauthorizedAccessException)
                {
                    if (attempt >= ReplaceAttempts)
                        throw;
                    Thread.Sleep(FirstRetryDelayMilliseconds * attempt);
                }
            }
        }
    }
}
