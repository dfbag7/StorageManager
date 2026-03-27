using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StorageManager.Api.Models;
using StorageManager.Core.Storage;

namespace StorageManager.Api.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class StorageController : ControllerBase
    {
        private readonly ILogger<StorageController> _logger;
        private readonly ILoggerFactory _loggerFactory;
        private readonly StorageConfig _storageConfig;
        private readonly CacheConfig _cacheConfig;
        private readonly IHostApplicationLifetime _hostApplicationLifetime;

        //
        // For a description of the approach see this https://andrewlock.net/making-getoradd-on-concurrentdictionary-thread-safe-using-lazy/
        //
        private static readonly ConcurrentDictionary<string, Lazy<Cache>> _cacheInstances = new ConcurrentDictionary<string, Lazy<Cache>>();

        public StorageController(ILogger<StorageController> logger, ILoggerFactory loggerFactory, IConfiguration config, IHostApplicationLifetime hostApplicationLifetime)
        {
            _logger = logger;
            _loggerFactory = loggerFactory;
            _storageConfig = new StorageConfig(config.GetSection("storages"));
            _cacheConfig = config.GetSection("cache").Get<CacheConfig>();

            _hostApplicationLifetime = hostApplicationLifetime;
        }

        private IStorage storageObjectFactory(string cacheName)
        {
            var config = _storageConfig.Get(cacheName);

            IStorage result;

            if(config is LocalStorageConfig)
            {
                var localConfig = config as LocalStorageConfig;
                _logger.LogDebug(HttpContext.TraceIdentifier + $" Creating LocalStorage name = '{cacheName}', RootPath = '{localConfig.RootPath}'");

                result = new LocalStorage(localConfig.RootPath);
            }
            else if(config is S3StorageConfig)
            {
                var s3Config = config as S3StorageConfig;

                _logger.LogDebug(HttpContext.TraceIdentifier + $" Creating S3Storage name = '{cacheName}', BucketName = '{s3Config.BucketName}', Prefix = '{s3Config.Prefix}', endpoint = '{s3Config.Endpoint}'");

                result = new S3Storage(s3Config.AccessKey, s3Config.SecretKey, s3Config.BucketName, s3Config.Prefix, s3Config.Endpoint);
            }
            else
            {
                throw new Exception("Invalid type of 'config' variable");
            }

            return result;
        }

        private Cache cacheObjectFactory(string cacheName)
        {
            var underlyingStorage = storageObjectFactory(cacheName);

            var maxCacheSize = _cacheConfig.MaxSizeMegabytes * 1024 * 1024; // convert to from MB to bytes

            return new Cache(underlyingStorage, Path.Join(_cacheConfig.BasePath, cacheName), _cacheConfig.RedisConnectionString, maxCacheSize, _loggerFactory, _hostApplicationLifetime.ApplicationStopping);
        }

        private Cache getCache(string name)
        {
            var lazyObject = _cacheInstances.GetOrAdd(name, new Lazy<Cache>(() => cacheObjectFactory(name)));
            return lazyObject.Value;
        }

        [HttpGet]
        public void DummyIndex()
        {
            //
        }

        /// <summary>
        /// Deletes the specified file from the remote storage.
        /// </summary>
        /// <param name="cancellationToken"></param>
        /// <param name="storage">Name of the storage according to the storages configuration file.</param>
        /// <param name="remotePathName">Full path name of the file to be deleted.</param>
        /// <returns></returns>
        [HttpPost("Delete")]
        public async Task Delete(CancellationToken cancellationToken, [FromQuery] string storage, [FromQuery] string remotePathName)
        {
            _logger.LogDebug(HttpContext.TraceIdentifier + " Delete: storage = '{storage}', remotePathName = '{remotePathName}'", storage, remotePathName);

            await getCache(storage).DeleteAsync(remotePathName, cancellationToken);
        }

        /// <summary>
        /// Checkout the specified file from the remote storage for read.
        /// Every single file can be checked out for read many times. Every checkout operation must be followed by corresponding checkin operation.
        /// </summary>
        /// <param name="storage"></param>
        /// <param name="remotePathName">Full path name of the file in the remote storage</param>
        /// <returns>Temporary link to the file in local file system. This link should be considered as read-only. Writing to it will damage the cache.</returns>
        [HttpPost("CheckoutForRead")]
        public async Task<string> CheckoutForRead(CancellationToken cancellationToken, [FromQuery] string storage, [FromQuery] string remotePathName)
        {
            _logger.LogDebug(HttpContext.TraceIdentifier + " CheckoutForRead input: storage = '{storage}', remotePathName = {remotePathName}", storage, remotePathName);
            var hardLink = await getCache(storage).CheckoutForReadAsync(remotePathName, cancellationToken);

            _logger.LogDebug(HttpContext.TraceIdentifier + " CheckoutForRead output: hardLink = {hardLink}", hardLink);

            return hardLink;
        }

        /// <summary>
        /// Checkin the specified file and invalidates the temporarly link to it.
        /// </summary>
        /// <param name="storage"></param>
        /// <param name="remotePathName">Full path name of the file in the remote storage</param>
        /// <param name="tempLink">Temporary read-only link returned by the CheckoutForRead() method</param>
        [HttpPost("CheckinForRead")]
        public async Task CheckinForRead(CancellationToken cancellationToken, [FromQuery] string storage, [FromQuery] string remotePathName, [FromQuery] string tempLink)
        {
            _logger.LogDebug(HttpContext.TraceIdentifier + " CheckinForRead input: storage = '{storage}', remotePathName = '{remotePathName}', tempLink = '{tempLink}'", storage, remotePathName, tempLink);

            await getCache(storage).CheckinForReadAsync(remotePathName, tempLink, cancellationToken);
        }

        /// <summary>
        /// Checkout the specified file from the remote storage for write.
        /// Every single file can be checked out for write many times. Every checkout operation must be followed by corresponding checking operation.
        /// </summary>
        /// <param name="storage"></param>
        /// <param name="remotePathName">Full path name of the file in the remote storage</param>
        /// <param name="localPathName">Full path name in local file system where to place copy of the file</param>
        [HttpPost("CheckoutForWrite")]
        public async Task CheckoutForWrite(CancellationToken cancellationToken, [FromQuery] string storage, [FromQuery] string remotePathName, [FromQuery] string localPathName)
        {
            _logger.LogDebug(HttpContext.TraceIdentifier + " CheckoutForWrite: storage = '{storage}', remotePathName = '{remotePathName}', localPathName = '{localPathName}'", storage, remotePathName, localPathName);

            await getCache(storage).CheckoutForWriteAsync(remotePathName, localPathName, cancellationToken);
        }

        /// <summary>
        /// Checkin the specified file and delete the local copy.
        /// Note that conflicts on updates are solved very simply - the latter checkin wins.
        /// </summary>
        /// <param name="storage"></param>
        /// <param name="remotePathName">Full path name of the file in the remote storage</param>
        /// <param name="localPathName">Full path name in local file system of the copy of the file</param>
        [HttpPost("CheckinForWrite")]
        public async Task CheckinForWrite(CancellationToken cancellationToken, [FromQuery] string storage, [FromQuery] string remotePathName, [FromQuery] string localPathName)
        {
            _logger.LogDebug(HttpContext.TraceIdentifier + " CheckinForWrite: storage = '{storage}', remotePathName = '{remotePathName}', localPathName = '{localPathName}'", storage, remotePathName, localPathName);

            await getCache(storage).CheckinForWriteAsync(remotePathName, localPathName, cancellationToken);
        }

        /// <summary>
        /// Serves specified file in passthru mode.
        /// </summary>
        /// <param name="storage"></param>
        /// <param name="remotePathName">Full path name of the file in the external storage</param>
        [HttpGet("GetFile")]
        public async Task<IActionResult> GetFile(CancellationToken cancellationToken, [FromQuery] string storage, [FromQuery] string remotePathName)
        {
            _logger.LogDebug(HttpContext.TraceIdentifier + " GetFile: storage = '{storage}', remotePathName = '{remotePathName}'", storage, remotePathName);

            var fileName = Path.GetFileName(remotePathName);

            new FileExtensionContentTypeProvider().TryGetContentType(fileName, out string mimeType);

            var stream = await getCache(storage).GetStreamForReading(remotePathName, cancellationToken);

            return new FileStreamResult(stream, String.IsNullOrEmpty(mimeType) ? "application/octet-stream" : mimeType)
            {
                FileDownloadName = fileName
            };
        }

        /// <summary>
        /// Put file to the remote storage. If the file already exists it will be overwritten.
        /// </summary>
        /// <param name="storage"></param>
        /// <param name="localPathName">Full path name in local file system of the file to add</param>
        /// <param name="remotePathName">Full path name in the remote storage where to place the file</param>
        [HttpPost("PutFile")]
        public async Task PutFile(CancellationToken cancellationToken, [FromQuery] string storage, [FromQuery] string localPathName, [FromQuery] string remotePathName)
        {
            _logger.LogDebug(HttpContext.TraceIdentifier + " PutFile: storage = '{storage}', localPathName = '{localPathName}', remotePathName = '{remotePathName}'", storage, localPathName, remotePathName);

            await getCache(storage).PutFileAsync(localPathName, remotePathName, cancellationToken);
        }

        /// <summary>
        /// Copies the given file with another name in the same storage. If the target file is already existing
        /// it will be overwritten.
        /// </summary>
        /// <param name="storage"></param>
        /// <param name="remotePathNameFrom">Fill path name in the remote storage of the source file</param>
        /// <param name="remotePathNameTo">Full path name in the remote storage of the target file</param>
        [HttpPost("CopyFile")]
        public async Task CopyFile(CancellationToken cancellationToken, [FromQuery] string storage, [FromQuery] string remotePathNameFrom, [FromQuery] string remotePathNameTo)
        {
            _logger.LogDebug(HttpContext.TraceIdentifier + " CopyFile: storage = '{storage}', remotePathNameFrom = '{remotePathNameFrom}', remotePathNameTo = '{remotePathNameTo}'", storage, remotePathNameFrom, remotePathNameTo);

            await getCache(storage).CopyAsync(remotePathNameFrom, remotePathNameTo, cancellationToken);
        }

        /// <summary>
        /// Deletes the specified directory and all contained files
        /// </summary>
        /// <param name="storage"></param>
        /// <param name="remotePath">Path to the directory to delete</param>
        /// <returns></returns>
        [HttpPost("DeleteDirectory")]
        public async Task DeleteDirectory(CancellationToken cancellationToken, [FromQuery] string storage, [FromQuery] string remotePath)
        {
            _logger.LogDebug(HttpContext.TraceIdentifier + " DeleteDirectory: storage = '{storage}', remotePath = '{remotePath}'", storage, remotePath);

            await getCache(storage).DeleteDirectoryAsync(remotePath, cancellationToken);
        }

        /// <summary>
        /// Checks if the specified file exists in the remote storage
        /// </summary>
        /// <param name="storage"></param>
        /// <param name="remotePathName">Full path name of the file in the remote storage</param>
        /// <returns></returns>
        [HttpPost("Exists")]
        public async Task<bool> Exists(CancellationToken cancellationToken, [FromQuery] string storage, [FromQuery] string remotePathName)
        {
            _logger.LogDebug(HttpContext.TraceIdentifier + " Exists input: storage = '{storage}', remotePathName = '{remotePathName}'", storage, remotePathName);

            var fileExists = await getCache(storage).Exists(remotePathName, cancellationToken);

            _logger.LogDebug(HttpContext.TraceIdentifier + " Exists output: fileExists = {fileExists}", fileExists);

            return fileExists;
        }
    }
}
