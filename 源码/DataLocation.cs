using System;
using System.IO;

namespace DeskCard
{
    internal static class DataLocation
    {
        private const string DataDirectoryName = "PinDo-Preview-Data";
        private const string TaskFileName = "tasks.json";
        private static readonly string[] StoreFiles =
        {
            TaskFileName, "tasks.colors.json", "tasks.statuses.json", "tasks.window.json"
        };

        internal static string DefaultTaskFile(string programDirectory)
        {
            return Path.GetFullPath(Path.Combine(programDirectory, DataDirectoryName, TaskFileName));
        }

        internal static void Prepare(string taskPath, string legacyDirectory)
        {
            string dataDirectory = Path.GetDirectoryName(taskPath);
            try
            {
                if (!Directory.Exists(dataDirectory))
                    InitializeDirectory(dataDirectory, legacyDirectory);

                string probe = Path.Combine(dataDirectory, Guid.NewGuid().ToString("N") + ".tmp");
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose))
                {
                    // A write probe catches read-only folders on startup.
                }
            }
            catch (IOException error) { throw StorageError(dataDirectory, error); }
            catch (UnauthorizedAccessException error) { throw StorageError(dataDirectory, error); }
        }

        private static void InitializeDirectory(string dataDirectory, string legacyDirectory)
        {
            string staging = dataDirectory + ".迁移-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(staging);
            try
            {
                if (!String.IsNullOrEmpty(legacyDirectory))
                {
                    foreach (string fileName in StoreFiles)
                        CopyLegacyFile(Path.Combine(legacyDirectory, fileName), Path.Combine(staging, fileName));
                }

                try { Directory.Move(staging, dataDirectory); }
                catch (IOException)
                {
                    if (!Directory.Exists(dataDirectory))
                        throw;
                }
            }
            finally
            {
                if (Directory.Exists(staging))
                    RemoveStagingDirectory(staging);
            }
        }

        private static void CopyLegacyFile(string source, string destination)
        {
            FileStream input;
            try { input = File.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
            catch (FileNotFoundException) { return; }
            catch (DirectoryNotFoundException) { return; }

            using (input)
            using (var output = File.Open(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
                output.Flush(true);
            }
        }

        private static void RemoveStagingDirectory(string staging)
        {
            try
            {
                foreach (string fileName in StoreFiles)
                    File.Delete(Path.Combine(staging, fileName));
                Directory.Delete(staging);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static IOException StorageError(string directory, Exception cause)
        {
            return new IOException("无法准备程序旁的「" + DataDirectoryName +
                "」文件夹。请确认该位置可以写入，且有权读取原来的任务文件。\n" +
                directory + "\n" + cause.Message, cause);
        }
    }
}
