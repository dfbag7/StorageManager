using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace StorageManager.Core.Utils
{
    public static class FileUtils
    {
        // Just set the default size according to the documentation: https://docs.microsoft.com/en-us/dotnet/api/system.io.stream.copytoasync
        private const int BUFFER_SIZE = 81920;

        /// <summary>
        /// Copies a file asynchronously, with ability to cancel the operation using the cancellation token. 
        /// Especially useful when copying large files.
        /// </summary>
        /// <param name="sourcePathName"></param>
        /// <param name="destinationPathName"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        public static async Task CopyAsync(string sourcePathName, string destinationPathName, CancellationToken cancellationToken)
        {
            try
            {
                using (var sourceStream = new FileStream(sourcePathName, FileMode.Open, FileAccess.Read, FileShare.Read, BUFFER_SIZE, FileOptions.Asynchronous | FileOptions.SequentialScan))
                using (var destinationStream = new FileStream(destinationPathName, FileMode.Create, FileAccess.Write, FileShare.None, BUFFER_SIZE, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await sourceStream.CopyToAsync(destinationStream, cancellationToken);
                }
            }
            catch(OperationCanceledException)
            {
                if (File.Exists(destinationPathName))
                {
                    File.Delete(destinationPathName);
                }
            }
        }
    }
}
