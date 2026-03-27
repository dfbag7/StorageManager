using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace StorageManager.Core.Storage
{
    public interface IStorage
    {
        /// <summary>
        /// Returns information about a file in the storage.
        /// </summary>
        /// <param name="remotePathName">Path name in the storage</param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        Task<Models.FileInfo> GetFileInfoAsync(string remotePathName, CancellationToken cancellationToken);

        /// <summary>
        /// Copies a file from the storage to the specified local path name.
        /// </summary>
        /// <param name="remotePathName">Path name in the storage</param>
        /// <param name="localPathName">Full local path name to place the file to</param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        Task GetFileAsync(string remotePathName, string localPathName, CancellationToken cancellationToken);

        /// <summary>
        /// Place a file to the storage.
        /// </summary>
        /// <param name="localPathName">Full local path name to get the file from</param>
        /// <param name="remotePathName">Path name in the storage to place the file to</param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        Task PutFileAsync(string localPathName, string remotePathName, CancellationToken cancellationToken);
        
        /// <summary>
        /// Get stream to read a file. Depending on the implementation, the file might be copied to a templorary local file before returning.
        /// In such case, the temporary file is automatically deleted on closing the stream.
        /// </summary>
        /// <param name="remotePathName">Path name in the storage</param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        Task<Stream> GetStreamForReadingAsync(string remotePathName, CancellationToken cancellationToken);

        /// <summary>
        /// Delete a file from the storage.
        /// </summary>
        /// <param name="remotePathName">Path name in the storage</param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        Task DeleteAsync(string remotePathName, CancellationToken cancellationToken);

        /// <summary>
        /// Delete a set of files from the storage.
        /// </summary>
        /// <param name="remotePathNames">A set of path names in the storage to delete</param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        Task DeleteAsync(IEnumerable<string> remotePathNames, CancellationToken cancellationToken);

        /// <summary>
        /// Recursively delete all files within a directory. The directory itself will be deleted as well.
        /// </summary>
        /// <param name="remotePath">Path in the storage</param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        Task<IList<string>> DeleteDirectoryAsync(string remotePath, CancellationToken cancellationToken);

        /// <summary>
        /// Get list of files in a directory, recursively.
        /// </summary>
        /// <param name="remotePath">Path in the storage</param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        Task<IList<string>> ListFilesAsync(string remotePath, CancellationToken cancellationToken);

        /// <summary>
        /// Copy file in the storage.
        /// </summary>
        /// <param name="remotePathNameFrom">Source path name in the storage</param>
        /// <param name="remotePathNameTo">Destination path name in the storage</param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        Task CopyAsync(string remotePathNameFrom, string remotePathNameTo, CancellationToken cancellationToken);

        /// <summary>
        /// Check if a file exists in the storage.
        /// </summary>
        /// <param name="remotePathName">Path name in the storage</param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        Task<bool> ExistsAsync(string remotePathName, CancellationToken cancellationToken);
    }
}
