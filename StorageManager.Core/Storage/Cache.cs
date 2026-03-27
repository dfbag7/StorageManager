using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Emet.FileSystems;
using StackExchange.Redis;
using StorageManager.Core.Utils;

namespace StorageManager.Core.Storage
{
    //
    // TODO: Implement IDispose to correctly cleanup the ConnectionMultiplexer instance
    //
    public class Cache
    {
        // This is the maximum supposed time a file can be locked for (e.g. while it is processed by an external utility).
        // Probably this needs to be configurable.
        private readonly TimeSpan _timeToKeepAttempting = new TimeSpan(0, 1, 0, 0, 0);
        private readonly TimeSpan _waitBetweenAttemps = new TimeSpan(0, 0, 0, 0, 500); 

        private long _maxCacheSize;

        // have to be on the same partition!
        private readonly string _cacheBaseDir;
        private readonly string _cacheTempDir;

        private readonly ILogger _logger;

        private IStorage _underlyingStorage;
        private ConnectionMultiplexer _redis;

        private CancellationToken _gracefulShutdownToken;

        private ConcurrentDictionary<string, CancellableLazyTask> _downloaders = new ConcurrentDictionary<string, CancellableLazyTask>();
        private ConcurrentDictionary<string, CancellableLazyTask> _uploaders = new ConcurrentDictionary<string, CancellableLazyTask>();

        // This is the maximum TTL for last access keys created in Redis. Make configurable?
        private readonly TimeSpan _maxKeyTtl = new TimeSpan(1, 0, 0, 0, 0); 

        public Cache(IStorage underlyingStorage, string basePath, string redisConnectionString, long maxCacheSize, ILoggerFactory loggerFactory, CancellationToken gracefulShutdownToken)
        {
            _cacheBaseDir = Path.Combine(basePath, "files");
            _cacheTempDir = Path.Combine(basePath, "temp");

            if (loggerFactory != null)
            {
                _logger = loggerFactory.CreateLogger<Cache>();
                _logger?.LogDebug("StorageManager.Core.Storage.Cache instance has been instantiated");
            }

            // Ensure cache directories exist
            Directory.CreateDirectory(_cacheBaseDir);
            Directory.CreateDirectory(_cacheTempDir);

            _underlyingStorage = underlyingStorage;
            _maxCacheSize = maxCacheSize;

            _gracefulShutdownToken = gracefulShutdownToken;

            _redis = ConnectionMultiplexer.Connect(redisConnectionString);
        }

        #region Private Methods

        private IDatabase _redisDb
        {
            get
            {
                return _redis.GetDatabase(); // TODO: implement the Redis database selection
            }
        }

        private string makeTempPathNameDownloading(FileIdentifier fileId)
        {
            return Path.Combine(_cacheBaseDir, fileId.CacheKey + ".downloading");
        }

        private string makeTempLinkPathName(FileIdentifier fileId)
        {
            // Include the cache key of the file, so that we can determine which file this temporary hardlink is related to.

            var name = fileId.CacheKey + "-" + Guid.NewGuid().ToString("N") + Path.GetExtension(fileId.PathName); 

            return Path.Combine(_cacheTempDir, name);
        }

        private string makePathNameInCache(FileIdentifier fileId)
        {
            return makePathNameInCache(fileId.CacheKey);
        }

        private string makePathNameInCache(string cacheKey)
        {
            return Path.Combine(_cacheBaseDir, cacheKey);
        }

        private bool isFileInCache(FileIdentifier fileId)
        {
            return File.Exists(makePathNameInCache(fileId));
        }

        private bool isFileDownloading(FileIdentifier fileId)
        {
            return File.Exists(makeTempPathNameDownloading(fileId));
        }

        private async Task updateLastAccessTime(FileIdentifier fileId, bool onlyIfExists = false)
        {
            await updateLastAccessTime(fileId.LastAccessKey, onlyIfExists);
        }

        private async Task updateLastAccessTime(string cacheKey, bool onlyIfExists = false)
        {
            if (onlyIfExists)
            {
                await _redisDb.StringSetAsync(cacheKey, DateTime.UtcNow.ToUnixTimestamp(), _maxKeyTtl, When.Exists);
            }
            else
            {
                await _redisDb.StringSetAsync(cacheKey, DateTime.UtcNow.ToUnixTimestamp(), _maxKeyTtl, When.Always);
            }
        }

        private async Task clearLastAccessTime(FileIdentifier fileId)
        {
            await clearLastAccessTime(fileId.LastAccessKey);
        }

        private async Task clearLastAccessTime(string cacheKey)
        {
            await _redisDb.KeyDeleteAsync(cacheKey);
        }

        private async Task setFileHasChangedFlag(FileIdentifier fileId)
        {
            await _redisDb.StringSetAsync(fileId.FileChangedKey, DateTime.UtcNow.ToUnixTimestamp());
        }

        private async Task<bool> getFileHasChangedFlag(FileIdentifier fileId)
        {
            return await getFileHasChangedFlag(fileId.FileChangedKey);
        }

        private async Task<bool> getFileHasChangedFlag(string cacheKey)
        {
            return await _redisDb.KeyExistsAsync(cacheKey);
        }

        private async Task clearFileHasChangedFlag(FileIdentifier fileId)
        {
            await clearFileHasChangedFlag(fileId.FileChangedKey);
        }

        private async Task clearFileHasChangedFlag(string cacheKey)
        {
            await _redisDb.KeyDeleteAsync(cacheKey);
        }

        private async Task reliablyDelete(string pathNameInCache, CancellationToken cancellationToken)
        {
            var success = false;
            var maxAttempts = (long)(_timeToKeepAttempting / _waitBetweenAttemps);
            var attemptsLeft = maxAttempts;
            do
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    File.Delete(pathNameInCache); // NB: simply Move() would ovewrite data of all hardlinks!
                    success = true;
                }
                catch(Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
                {
                    attemptsLeft--;
                    if (attemptsLeft <= 0)
                    {
                        _logger?.LogDebug("Deleting file '{pathNameInCache}' failed after {maxAttempts} attempts", pathNameInCache, maxAttempts);
                        throw ex;
                    }

                    _logger?.LogDebug("Deleting file '{pathNameInCache}' failed. Will try again. Attempts left: {attemptsLeft}", pathNameInCache, attemptsLeft);
                    await Task.Delay(500, cancellationToken);
                }
            }
            while (!success);
        }

        private async Task reliablyMove(string pathNameFrom, string pathNameTo, CancellationToken cancellationToken)
        {
            var success = false;
            var maxAttempts = (long)(_timeToKeepAttempting / _waitBetweenAttemps);
            var attemptsLeft = maxAttempts;
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
      
                try
                {
                    File.Move(pathNameFrom, pathNameTo, true);
                    success = true;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
                {
                    attemptsLeft--;
                    if (attemptsLeft <= 0)
                    {
                        _logger?.LogDebug("Moving file '{pathNameFrom}' to '{pathNameTo}' failed after {maxAttempts} attempts", pathNameFrom, pathNameTo, maxAttempts);
                        throw ex;
                    }

                    _logger?.LogDebug("Moving file '{pathNameFrom}' to '{pathNameTo}' failed. Will try again. Attemps left: {attemptsLeft}", pathNameFrom, pathNameTo, attemptsLeft);
                    await Task.Delay(500, cancellationToken);
                }
            }
            while (!success);
        }

        private async Task reliablyCopy(string pathNameFrom, string pathNameTo, CancellationToken cancellationToken)
        {
            var success = false;
            var maxAttempts = (long)(_timeToKeepAttempting / _waitBetweenAttemps);
            var attemptsLeft = maxAttempts;
            do
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    await FileUtils.CopyAsync(pathNameFrom, pathNameTo, cancellationToken);
                    success = true;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
                {
                    attemptsLeft--;
                    if (attemptsLeft <= 0)
                    {
                        _logger?.LogDebug("Copying file '{pathNameFrom}' to '{pathNameTo}' failed after {maxAttempts} attempts", pathNameFrom, pathNameTo, maxAttempts);
                        throw ex;
                    }

                    _logger?.LogDebug("Copying file '{pathNameFrom}' to '{pathNameTo}' failed. Will try again. Attemps left: {attemptsLeft}", pathNameFrom, pathNameTo, attemptsLeft);
                    await Task.Delay(500, cancellationToken);
                }
            }
            while (!success);
        }

        private async Task checkAndEvict(string cacheKeyOfNewFile, long sizeOfNewFile)
        {
            var dirInfo = new DirectoryInfo(_cacheBaseDir);
            var fileInfos = new List<FileInfo>(dirInfo.GetFiles("*.")); // list files with no extension only
            var cacheSize = 0L;

            // Calculate current cache size
            foreach (var fileInfo in fileInfos)
            {
                // If the file we're going to add is already exist in the cache (i.e. a previous version)
                // then count only the difference between old and new size.
                if (String.Compare(fileInfo.Name, cacheKeyOfNewFile, true) == 0)
                {
                    cacheSize += fileInfo.GetLengthOrZero() - sizeOfNewFile;
                }
                else
                {
                    cacheSize += fileInfo.GetLengthOrZero();
                }
            }

            var needToFree = Math.Max(0, cacheSize - _maxCacheSize);

            // If we really need to free up some space...
            if (needToFree > 0)
            {
                // Each tuple has 3 elements: cache key, last access time, and the file size
                var fileList = new List<Tuple<string, DateTime, long>>(fileInfos.Count);

                // Get list of files in the cache and sort them by last access time accending
                foreach (var fileInfo in fileInfos)
                {
                    // Skip the file we're going to add
                    if (String.Compare(fileInfo.Name, cacheKeyOfNewFile, true) == 0)
                        continue;

                    var lastAccessTime = DateTimeOffset.UnixEpoch.UtcDateTime;
                    var value = await _redisDb.StringGetAsync(FileIdentifier.MakeLastAccessKey(fileInfo.Name));
                    if (!value.IsNullOrEmpty)
                    {
                        long longVal;
                        if (long.TryParse(value.ToString(), out longVal))
                        {
                            lastAccessTime = Utils.Extensions.FromUnixTimestamp(longVal);
                        }
                    }

                    if(fileInfo.Exists)
                    {
                        fileList.Add(Tuple.Create(fileInfo.Name, lastAccessTime, fileInfo.GetLengthOrZero()));
                    }
                }
                
                // sort accending by last access time
                fileList.Sort((left, right) =>
                {
                    return left.Item2.CompareTo(right.Item2);
                });

                var freedUp = 0L;
                foreach(var tuple in fileList)
                {
                    // Skip changed files - we cannot evict them before they're uploaded to the cloud
                    if (await getFileHasChangedFlag(FileIdentifier.MakeFileChangedKey(tuple.Item1)))
                    {
                        continue;
                    }

                    var fullPathName = makePathNameInCache(tuple.Item1);

                    var successfulyDeleted = true;
                    try
                    {
                        File.Delete(fullPathName);
                        _logger?.LogDebug("Evicting file {fullPathName} from the cache succeeded", fullPathName);
                    }
                    catch (Exception ex) when(ex is UnauthorizedAccessException || ex is IOException)
                    {
                        _logger?.LogDebug("Evicting file {fullPathName} from the cache failed", fullPathName);
                        successfulyDeleted = false;
                    }

                    if(successfulyDeleted)
                    {
                        freedUp += tuple.Item3;

                        // Do not await
                        #pragma warning disable CS4014
                        clearFileHasChangedFlag(FileIdentifier.MakeFileChangedKey(tuple.Item1));
                        clearLastAccessTime(FileIdentifier.MakeLastAccessKey(tuple.Item1));
                        #pragma warning restore CS4014
                    }
                    else
                    {
                        await updateLastAccessTime(FileIdentifier.MakeLastAccessKey(tuple.Item1), true);
                    }

                    if (freedUp >= needToFree)
                        break;
                }
            }
        }

        /// <summary>
        /// Creates a CancellableLazyTask instance for the given remotePathName.
        /// </summary>
        /// <param name="remotePathName"></param>
        /// <param name="gracefulShutdownToken"></param>
        /// <returns></returns>
        private CancellableLazyTask makeDownloader(string remotePathName, CancellationToken gracefulShutdownToken)
        {
            return new CancellableLazyTask(gracefulShutdownToken, (cancellationToken) =>
            {
                return async () => 
                {
                    //TODO: Restart in case of network issues
                    //TODO: Implement a method to resync the cache - that is, to upload all changed files.

                    _logger?.LogInformation("Downloading of file '{remotePathName}'", remotePathName);

                    var fileId = new FileIdentifier(remotePathName);

                    try
                    {
                        // If the file is already downloading (i.e. there is a corresponding temporary file) then return
                        if (isFileDownloading(fileId))
                        {
                            // This code should never be executed. If it is then something goes wrong.
                            _logger?.LogWarning("Downloading of file '{remotePathName}' is not completed because the file is already being downloaded. This should never happen. Something goes wrong.", remotePathName);
                            return;
                        }

                        // If the file is already in the cache then return
                        if (isFileInCache(fileId))
                        {
                            _logger?.LogInformation("Downloading of file '{remotePathName}' is not completed because the file is already in the cache", remotePathName);
                            return;
                        }

                        var tempPathNameInCache = makeTempPathNameDownloading(fileId);
                        var pathNameInCache = makePathNameInCache(fileId);

                        // Download the file to the temporary file
                        await _underlyingStorage.GetFileAsync(fileId.PathName, tempPathNameInCache, cancellationToken);

                        // Now the file is downloaded to a temporary file
                        await checkAndEvict(fileId.CacheKey, (new FileInfo(tempPathNameInCache).Length));

                        // Move the downloaded file to the cache
                        await reliablyDelete(pathNameInCache, cancellationToken);
                        await reliablyMove(tempPathNameInCache, pathNameInCache, cancellationToken);

                        await updateLastAccessTime(fileId);

                        _logger?.LogInformation("Downloading of file '{remotePathName}' is completed", remotePathName);
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogInformation("Downloading of file '{remotePathName}' is failed due to the error: {exception}", remotePathName, ex.ToString());

                        throw ex;
                    }
                    finally
                    {
                        // Remove self from _downloaders
                        _downloaders.TryRemove(fileId.PathName, out _);
                    }
                };
            });
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="remotePathName"></param>
        /// <param name="gracefulShutdownToken"></param>
        /// <returns></returns>
        private CancellableLazyTask makeUploader(string remotePathName, CancellationToken gracefulShutdownToken)
        {
            return new CancellableLazyTask(gracefulShutdownToken, (cancellationToken) =>
            {
                return async () =>
                {
                    var success = false;
                    var maxAttempts = (long)(_timeToKeepAttempting / _waitBetweenAttemps);
                    var attemptsLeft = maxAttempts;

                    var fileId = new FileIdentifier(remotePathName);

                    try
                    {
                        do
                        {
                            try
                            {
                                _logger?.LogInformation("Uploading of file '{remotePathName}'", remotePathName);

                                if (!isFileInCache(fileId))
                                {
                                    _logger?.LogInformation("Uploading of file '{remotePathName}' is not completed because the file is not in the cache", remotePathName);
                                    return;
                                }

                                var tempLinkPathName = createTempLink(fileId);

                                // Upload the file from the cache to the _underlyingStorage
                                await _underlyingStorage.PutFileAsync(tempLinkPathName, fileId.PathName, cancellationToken);

                                await reliablyDelete(tempLinkPathName, cancellationToken);

                                await Task.WhenAll(
                                    clearFileHasChangedFlag(fileId),
                                    updateLastAccessTime(fileId, true)
                                );

                                _logger?.LogInformation("Uploading of file '{remotePathName}' is completed", remotePathName);
                                success = true;
                            }
                            catch (Exception ex)
                            {
                                if (ex is UnauthorizedAccessException || ex is IOException)
                                {
                                    attemptsLeft--;
                                    if (attemptsLeft <= 0)
                                    {
                                        _logger?.LogInformation("Uploading of file '{remotePathName}' is failed due to the error: {exception} after {maxAttempts} attempts", remotePathName, ex.ToString(), attemptsLeft, maxAttempts);
                                        throw ex;
                                    }

                                    _logger?.LogInformation("Uploading of file '{remotePathName}' is failed due to the error: {exception}. Attempts left: {attemptsLeft}", remotePathName, ex.ToString(), attemptsLeft);
                                    await Task.Delay(1000);
                                }
                                else
                                {
                                    _logger?.LogInformation("Uploading of file '{remotePathName}' is failed due to the error: {exception}", remotePathName, ex.ToString());
                                    throw ex;
                                }
                            }
                        }
                        while (!success);
                    }
                    finally
                    {
                        // Remove self from _uploaders
                        _uploaders.TryRemove(fileId.PathName, out _);
                    }
                };
            });
        }

        private async Task ensureDownloadedAsync(FileIdentifier fileId, CancellationToken gracefulShutdownToken)
        {
            if (isFileInCache(fileId))
                return;

            try
            {
                var lazyTask = _downloaders.GetOrAdd(fileId.PathName, (remotePathName) => makeDownloader(remotePathName, gracefulShutdownToken));
                await lazyTask.Task;
            }
            catch(OperationCanceledException ex)
            {
                _logger?.LogInformation("Operation was canceled when downloading '{remotePathName}'", fileId.PathName);
                throw ex;
            }

            //Now the file is in the local cache directory.
        }

        private void initiateUpload(FileIdentifier fileId, CancellationToken gracefulShutdownToken)
        {
            if (!isFileInCache(fileId))
                return; // throw error?

            // Cancel other uploading of the same file, if any
            _uploaders.TryRemove(fileId.PathName, out CancellableLazyTask existingUploader);
            if (existingUploader != null)
            {
                existingUploader.Cancel();
            }

            var lazyTask = _uploaders.GetOrAdd(fileId.PathName, (remotePathName) => makeUploader(remotePathName, gracefulShutdownToken));
            
            #pragma warning disable CS4014
            // The uploader tasks are of "launch-and-forget" type, 
            // so do not await the task, just ensure it is created and leave it running to completion
            var task = lazyTask.Task;

            // Set up a continuation so that we can log the fact that the task has been canceled
            task.ContinueWith((tsk) =>
            {
                _logger?.LogInformation("Operation was canceled when uploading '{remotePathName}'", fileId.PathName);
            }, TaskContinuationOptions.OnlyOnCanceled);

            // Do not await
            updateLastAccessTime(fileId);
            #pragma warning restore CS4014   

            //Now the file is in the local cache, but may be not coherent with the cloud.
            // Hovewer, it is available to use from the local cache.
        }

        private string createTempLink(FileIdentifier fileId)
        {
            var tempLinkPathName = makeTempLinkPathName(fileId);
            var pathNameInCache = makePathNameInCache(fileId);

            FileSystem.CreateHardLink(pathNameInCache, tempLinkPathName);

            return tempLinkPathName;
        }

        #endregion Private Methods

        #region Public Methods

        /// <summary>
        /// 
        /// </summary>
        /// <param name="remotePathName"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        public async Task DeleteAsync(string remotePathName, CancellationToken cancellationToken)
        {
            var fileId = new FileIdentifier(remotePathName);

            // We need to cancel existing uploading, if any, before deleting the file. But, until cancelling 
            // is implemented, we're just not trying to delete the file from cache if there is an active uploading.
            // Also, if the file is been uploading right now, it makes no sense to delete it from the underlying storage.

            if (! await getFileHasChangedFlag(fileId) )
            {
                using(var tokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _gracefulShutdownToken))
                {
                    await _underlyingStorage.DeleteAsync(fileId.PathName, tokenSource.Token);

                    // NB: Hardlinks pointing to the same data may still exist. 
                    //     The disk space will be actually reclaimed after all those hardlinks are deleted.
                    await reliablyDelete(makePathNameInCache(fileId), tokenSource.Token);

                    await Task.WhenAll(
                        clearFileHasChangedFlag(fileId),
                        clearLastAccessTime(fileId)
                    );
                }
            }
            else
            {
                _logger?.LogDebug("The file '{file}' has changed flag - cannot delete");
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="remotePathName"></param>
        /// <returns></returns>
        public async Task<string> CheckoutForReadAsync(string remotePathName, CancellationToken cancellationToken)
        {
            var fileId = new FileIdentifier(remotePathName);

            await ensureDownloadedAsync(fileId, cancellationToken);
  
            var hardLink = createTempLink(fileId);

            await updateLastAccessTime(fileId);

            return hardLink;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="remotePathName"></param>
        /// <param name="tempLink"></param>
        /// <returns></returns>
        public async Task CheckinForReadAsync(string remotePathName, string tempLink, CancellationToken cancellationToken)
        {
            var fileId = new FileIdentifier(remotePathName);

            await reliablyDelete(tempLink, cancellationToken);

            await updateLastAccessTime(fileId, true);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="remotePathName"></param>
        /// <param name="localPathName"></param>
        /// <returns></returns>
        public async Task CheckoutForWriteAsync(string remotePathName, string localPathName, CancellationToken cancellationToken)
        {
            var fileId = new FileIdentifier(remotePathName);

            await ensureDownloadedAsync(fileId, cancellationToken);

            var tempLink = createTempLink(fileId);
            try
            {
                var tempPathName = localPathName + ".temp";

                await FileUtils.CopyAsync(tempLink, tempPathName, cancellationToken);
                File.Move(tempPathName, localPathName, true);
            }
            finally
            {
                await reliablyDelete(tempLink, cancellationToken);
            }

            await updateLastAccessTime(fileId, true);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="remotePathName"></param>
        /// <param name="localPathName"></param>
        /// <returns></returns>
        public async Task CheckinForWriteAsync(string remotePathName, string localPathName, CancellationToken cancellationToken)
        {
            var fileId = new FileIdentifier(remotePathName);

            await setFileHasChangedFlag(fileId);

            await checkAndEvict(fileId.CacheKey, (new FileInfo(localPathName)).Length);

            var pathNameInCache = makePathNameInCache(fileId);
            var tempPathName = pathNameInCache + "." + Guid.NewGuid().ToString("N");
            await FileUtils.CopyAsync(localPathName, tempPathName, cancellationToken);

            // Delete the original file
            await reliablyDelete(localPathName, cancellationToken);

            // NB: 
            // 1. There is a syncronization issue here. Other thread may found that the file is deleted from the cache,
            //    and initiate a new download, which may override the changed file then. This possibility must be addressed 
            //    when downloading file from the cloud.
            // 2. We have to delete existing file, because it may have hardlinks pointing to the same data. In such a case,
            //    Move() will overwrite the data of all related hardlinks, but this is not what we want - the data pointed by
            //    the hardlinks must remain untouched when overwritting the cache file.
            await reliablyDelete(pathNameInCache, cancellationToken);
            await reliablyMove(tempPathName, pathNameInCache, cancellationToken);

            // NB: This operation can be cancelled only on shutdown, not on cancelling current request.
            //     That's why the _gracefulShutdownToken is used here.
            initiateUpload(fileId, _gracefulShutdownToken);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="remotePathName"></param>
        /// <returns></returns>
        public async Task<Stream> GetStreamForReading(string remotePathName, CancellationToken cancellationToken)
        {
            var fileId = new FileIdentifier(remotePathName);

            if(isFileInCache(fileId))
            {
                // provide stream from the cache
                var tempLinkPathName = createTempLink(fileId);
                var stream = new CachedFileStream(tempLinkPathName);
                stream.OnDisposed += (sender, args) =>
                {
                    reliablyDelete(tempLinkPathName, cancellationToken).Wait();
                    updateLastAccessTime(fileId, true).Wait();
                };

                return stream;
            }
 
            // provide stream from the underlying storage
            return await _underlyingStorage.GetStreamForReadingAsync(remotePathName, cancellationToken);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="localPathName"></param>
        /// <param name="remotePathName"></param>
        /// <returns></returns>
        public async Task PutFileAsync(string localPathName, string remotePathName, CancellationToken cancellationToken)
        {
            var fileId = new FileIdentifier(remotePathName);

            await setFileHasChangedFlag(fileId);

            await checkAndEvict(fileId.CacheKey, (new FileInfo(localPathName)).Length);

            var pathNameInCache = makePathNameInCache(fileId);
            var tempPathName = pathNameInCache + "." + Guid.NewGuid().ToString("N");
            await FileUtils.CopyAsync(localPathName, tempPathName, cancellationToken);

            await reliablyDelete(pathNameInCache, cancellationToken);
            await reliablyMove(tempPathName, pathNameInCache, cancellationToken);

            initiateUpload(fileId, _gracefulShutdownToken);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="remotePathNameFrom"></param>
        /// <param name="remotePathNameTo"></param>
        /// <returns></returns>
        public async Task CopyAsync(string remotePathNameFrom, string remotePathNameTo, CancellationToken cancellationToken)
        {
            // If the file is already in the cache and it has been changed then copy it in the cache and mark it as changed
            var fileIdFrom = new FileIdentifier(remotePathNameFrom);
            var fileIdTo = new FileIdentifier(remotePathNameTo);

            if(await getFileHasChangedFlag(fileIdFrom))
            {
                await setFileHasChangedFlag(fileIdTo);

                var pathNameInCacheFrom = makePathNameInCache(fileIdFrom);
                var pathNameInCacheTo = makePathNameInCache(fileIdTo);

                await checkAndEvict(fileIdTo.CacheKey, (new FileInfo(pathNameInCacheFrom)).Length);

                await reliablyCopy(pathNameInCacheFrom, pathNameInCacheTo, cancellationToken);

                initiateUpload(fileIdTo, cancellationToken);
            }
            else
            {
                // Just make copy in the cloud. Do not download the source file nor the target file.
                await _underlyingStorage.CopyAsync(remotePathNameFrom, remotePathNameTo, cancellationToken);
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="remotePath"></param>
        /// <returns></returns>
        public async Task DeleteDirectoryAsync(string remotePath, CancellationToken cancellationToken)
        {
            var deletedFiles = await _underlyingStorage.DeleteDirectoryAsync(remotePath, cancellationToken);

            var taskList = new List<Task>();

            foreach(var fileInCache in deletedFiles)
            {
                var fileId = new FileIdentifier(fileInCache);
                if (isFileInCache(fileId))
                {
                    taskList.Add(Task.Run(async () => 
                    {
                        await reliablyDelete(makePathNameInCache(fileId), cancellationToken);

                        // Do not await
                        #pragma warning disable CS4014
                        clearFileHasChangedFlag(fileId);
                        clearLastAccessTime(fileId);
                        #pragma warning restore CS4014
                    }, cancellationToken));
                }
            }

            await Task.WhenAll(taskList);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="remotePathName"></param>
        /// <returns></returns>
        public async Task<bool> Exists(string remotePathName, CancellationToken cancellationToken)
        {
            var fileId = new FileIdentifier(remotePathName);

            if(isFileInCache(fileId))
            {
                return true;
            }

            return await _underlyingStorage.ExistsAsync(remotePathName, cancellationToken);
        }

        #endregion Public Methods
    }
}
