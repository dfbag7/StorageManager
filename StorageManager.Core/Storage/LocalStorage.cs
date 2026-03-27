using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using StorageManager.Core.Utils;

namespace StorageManager.Core.Storage
{
    public class LocalStorage : IStorage
    {
        private readonly string _rootPath;

        public LocalStorage(string rootPath)
        {
            if( !Path.IsPathFullyQualified(rootPath) )
            {
                throw new ArgumentException($"Local storage root path is not rooted: {rootPath}", "rootPath");
            }

            if (!Directory.Exists(rootPath))
            {
                throw new ArgumentException($"Local storage root path does not exist: {rootPath}", "rootPath");
            }

            _rootPath = rootPath;

            if( !Path.EndsInDirectorySeparator(_rootPath) )
            {
                _rootPath += Path.AltDirectorySeparatorChar;
            }
        }

        private string makeFullPathNameInStorage(string remotePathName)
        {
            return Path.Combine(_rootPath, remotePathName);
        }

        private string makeRelativePathNameInStorage(string remotePathName)
        {
            return Path.GetRelativePath(_rootPath, remotePathName);
        }

        #region IStorage implementation
 
        public async Task CopyAsync(string remotePathNameFrom, string remotePathNameTo, CancellationToken cancellationToken)
        {
            var fullPathNameTo = makeFullPathNameInStorage(remotePathNameTo);

            Directory.CreateDirectory(Path.GetDirectoryName(fullPathNameTo));

            await FileUtils.CopyAsync(makeFullPathNameInStorage(remotePathNameFrom), fullPathNameTo, cancellationToken);
        }

        public async Task DeleteAsync(string remotePathName, CancellationToken cancellationToken)
        {
            await Task.Run(() =>
            {
                var fullPathName = makeFullPathNameInStorage(remotePathName);

                File.Delete(fullPathName);
            }, cancellationToken);
        }

        public async Task DeleteAsync(IEnumerable<string> remotePathNames, CancellationToken cancellationToken)
        {
            var taskList = new List<Task>();

            foreach(var remotePathName in remotePathNames)
            {
                cancellationToken.ThrowIfCancellationRequested();

                taskList.Add(this.DeleteAsync(remotePathName, cancellationToken));
            }

            // TODO: *Some* of the files might be not deleted here. Need to check each task for error.
            await Task.WhenAll(taskList);
        }

        public async Task<IList<string>> DeleteDirectoryAsync(string remotePath, CancellationToken cancellationToken)
        {
            return await Task<IList<string>>.Run(() =>
            {
                var result = new List<string>(50);
                try
                {
                    var fileEnumerator = Directory.EnumerateFiles(makeFullPathNameInStorage(remotePath), "*.*", SearchOption.AllDirectories);
                    foreach (var fullPathName in fileEnumerator)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        result.Add(makeRelativePathNameInStorage(fullPathName));
                    }

                    Directory.Delete(makeFullPathNameInStorage(remotePath), true);
                }
                catch(DirectoryNotFoundException)
                {
                    // Ignore the exception
                }

                return result;
            }, cancellationToken);
        }

        public async Task<bool> ExistsAsync(string remotePathName, CancellationToken cancellationToken)
        {
            return await Task<bool>.Run(() =>
            {
                return File.Exists(makeFullPathNameInStorage(remotePathName));
            }, cancellationToken);
        }

        public async Task GetFileAsync(string remotePathName, string localPathName, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(localPathName));

            await FileUtils.CopyAsync(makeFullPathNameInStorage(remotePathName), localPathName, cancellationToken);
        }

        public async Task<Models.FileInfo> GetFileInfoAsync(string remotePathName, CancellationToken cancellationToken)
        {
            return await Task<Models.FileInfo>.Run(() =>
            {
                var systemFileInfo = new FileInfo(makeFullPathNameInStorage(remotePathName));

                return new Models.FileInfo
                {
                    PathName = remotePathName,
                    Size = systemFileInfo.Length,
                };
            }, cancellationToken);
        }

        public async Task<Stream> GetStreamForReadingAsync(string remotePathName, CancellationToken cancellationToken)
        {
            return await Task<Stream>.Run(() =>
            {
                return new FileStream(makeFullPathNameInStorage(remotePathName), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            }, cancellationToken);
        }

        public async Task<IList<string>> ListFilesAsync(string remotePath, CancellationToken cancellationToken)
        {
            return await Task<IList<string>>.Run(() =>
            {
                var result = new List<string>(50);
                var fileEnumerator = Directory.EnumerateFiles(makeFullPathNameInStorage(remotePath), "*.*", SearchOption.AllDirectories);
                foreach(var fullPathName in fileEnumerator)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    result.Add(makeRelativePathNameInStorage(fullPathName));
                }

                return result;
            }, cancellationToken);
        }

        public async Task PutFileAsync(string localPathName, string remotePathName, CancellationToken cancellationToken)
        {
            var fullPathName = makeFullPathNameInStorage(remotePathName);

            Directory.CreateDirectory(Path.GetDirectoryName(fullPathName));

            await FileUtils.CopyAsync(localPathName, fullPathName, cancellationToken);
        }

        #endregion IStorage implementation
    }
}
