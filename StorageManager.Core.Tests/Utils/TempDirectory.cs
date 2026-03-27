using System;
using System.Diagnostics;
using System.IO;

namespace StorageManager.Core.Tests.Utils
{
    public interface ITempDirectory : IDisposable
    {
        string Name { get; }
        string GetTempFile(string aFileName);
    }

    public class TempDirectory : ITempDirectory
    {
        public string Name { get; private set; }

        public static ITempDirectory Create()
        {
            var stack = new StackTrace(1);
            var sf = stack.GetFrame(0);

            return new TempDirectory($"{sf.GetMethod().Name}-{Guid.NewGuid()}");
        }

        public TempDirectory(string dirName)
        {
            if (String.IsNullOrEmpty(dirName))
            {
                throw new ArgumentException("dirName");
            }

            Name = Path.Combine(Path.GetTempPath(), "xUnit", dirName);
            Directory.CreateDirectory(Name);
        }

        public string GetTempFile(string aFileName)
        {
            return Path.Combine(Name, aFileName);
        }

        public void Dispose()
        {
            if (Name.Length < 10)
            {
                throw new InvalidOperationException(String.Format("Directory name seems to be invalid. Do not delete recursively your hard disc.", Name));
            }

            // Delete all files in the temp directory and the directory itself
            Directory.Delete(Name, true);
        }
    }
}
