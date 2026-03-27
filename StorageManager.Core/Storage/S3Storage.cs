using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Amazon;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Transfer;

namespace StorageManager.Core.Storage
{
    public class S3Storage : IStorage, IDisposable
    {
        private const int MAX_OBJECTS_PER_REQUEST = 1000;

        private IAmazonS3 _s3Client;
        private readonly string _prefix;
        private readonly string _bucketName;

        public S3Storage(string accessKey, string secretKey, string bucketName, string prefix, string endpoint)
        {
            _bucketName = bucketName;

            // If prefix is not empty make sure it ends with a path separator
            _prefix = String.IsNullOrEmpty(prefix) ? String.Empty : prefix.TrimEnd('/') + '/';

            if(String.IsNullOrEmpty(endpoint))
            {
                // This is for AWS S3 connection

                // Try to determine the bucket region
                string bucketLocation = null;
                using (var tempClient = new AmazonS3Client(accessKey, secretKey, RegionEndpoint.USWest1)) // use default region for the temp client
                {
                    bucketLocation = tempClient.GetBucketLocationAsync(_bucketName).Result.Location.Value;
                }

                _s3Client = new AmazonS3Client(accessKey, secretKey, RegionEndpoint.GetBySystemName(bucketLocation));
            }
            else
            {
                // This is for DO Spaces connection
                _s3Client = new AmazonS3Client(accessKey, secretKey, new AmazonS3Config
                {
                    SignatureVersion = "v2",
                    ServiceURL = endpoint
                });
            }
        }

        private string applyPrefix(string remotePathName)
        {
            return Path.Combine(_prefix, remotePathName);
        }

        private string removePrefix(string remotePathName)
        {
            return remotePathName.StartsWith(_prefix) ? remotePathName.Substring(_prefix.Length) : remotePathName;
        }

        #region IStorage implementation

        public async Task GetFileAsync(string remotePathName, string localPathName, CancellationToken cancellationToken)
        {
            var fileTransferUtility = new TransferUtility(_s3Client);

            await fileTransferUtility.DownloadAsync(localPathName, _bucketName, applyPrefix(remotePathName), cancellationToken);
        }

        public async Task<Stream> GetStreamForReadingAsync(string remotePathName, CancellationToken cancellationToken)
        {
            var request = new GetObjectRequest
            {
                BucketName = _bucketName,
                Key = applyPrefix(remotePathName),
            };

            var response = await _s3Client.GetObjectAsync(request, cancellationToken);

            return new CachedResponseStream(response);
        }

        public async Task PutFileAsync(string localPathName, string remotePathName, CancellationToken cancellationToken)
        {
            var fileTransferUtility = new TransferUtility(_s3Client);

            using(var stream = new FileStream(localPathName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                await fileTransferUtility.UploadAsync(stream, _bucketName, applyPrefix(remotePathName), cancellationToken);
            }
        }

        public async Task DeleteAsync(string remotePathName, CancellationToken cancellationToken)
        {
            await _s3Client.DeleteObjectAsync(_bucketName, applyPrefix(remotePathName), cancellationToken);
        }

        public async Task DeleteAsync(IEnumerable<string> remotePathNames, CancellationToken cancellationToken)
        {
            var taskList = new List<Task>();

            var objectsToDelete = new List<KeyVersion>();
            foreach (var remotePathName in remotePathNames)
            {
                objectsToDelete.Add(new KeyVersion() { Key = applyPrefix(remotePathName) });

                if (objectsToDelete.Count == MAX_OBJECTS_PER_REQUEST)
                {
                    var deleteRequest = new DeleteObjectsRequest
                    {
                        BucketName = _bucketName,
                        Objects = objectsToDelete
                    };

                    taskList.Add(_s3Client.DeleteObjectsAsync(deleteRequest, cancellationToken));

                    objectsToDelete = new List<KeyVersion>();
                }
            }

            // TODO: *Some* of the files might be not deleted here. Need to check each task for error and redo the failed tasks.
            await Task.WhenAll(taskList);
        }

        public async Task CopyAsync(string remotePathNameFrom, string remotePathNameTo, CancellationToken cancellationToken)
        {
            await _s3Client.CopyObjectAsync(_bucketName, applyPrefix(remotePathNameFrom), _bucketName, applyPrefix(remotePathNameTo), cancellationToken);
        }

        public async Task<IList<string>> DeleteDirectoryAsync(string remotePath, CancellationToken cancellationToken)
        {
            var result = new List<string>();

            var listRequest = new ListObjectsV2Request
            {
                BucketName = _bucketName,
                Prefix = applyPrefix(remotePath),
                MaxKeys = MAX_OBJECTS_PER_REQUEST
            };

            var taskList = new List<Task>();

            ListObjectsV2Response listResponse;
            do
            {
                listResponse = await _s3Client.ListObjectsV2Async(listRequest, cancellationToken);

                var deleteRequest = new DeleteObjectsRequest
                {
                    BucketName = _bucketName
                };

                foreach (var obj in listResponse.S3Objects)
                {
                    deleteRequest.AddKey(obj.Key);
                    result.Add(removePrefix(obj.Key));
                }

                taskList.Add(_s3Client.DeleteObjectsAsync(deleteRequest, cancellationToken));

                listRequest.ContinuationToken = listResponse.NextContinuationToken;
            } while (listResponse.IsTruncated);

            // TODO: *Some* of the files might be not deleted here. Need to check each task for error and redo the failed tasks.
            await Task.WhenAll(taskList);

            return result;
        }

        public async Task<IList<string>> ListFilesAsync(string remotePath, CancellationToken cancellationToken)
        {
            var result = new List<string>();

            var listRequest = new ListObjectsV2Request
            {
                BucketName = _bucketName,
                Prefix = applyPrefix(remotePath),
                MaxKeys = MAX_OBJECTS_PER_REQUEST
            };

            ListObjectsV2Response listResponse;
            do
            {
                cancellationToken.ThrowIfCancellationRequested();

                listResponse = await _s3Client.ListObjectsV2Async(listRequest, cancellationToken);

                foreach (var obj in listResponse.S3Objects)
                {
                    result.Add(removePrefix(obj.Key));
                }

                listRequest.ContinuationToken = listResponse.NextContinuationToken;
            } while (listResponse.IsTruncated);

            return result;
        }

        public async Task<Models.FileInfo> GetFileInfoAsync(string remotePathName, CancellationToken cancellationToken)
        {
            var listRequest = new ListObjectsV2Request
            {
                BucketName = _bucketName,
                Prefix = applyPrefix(remotePathName),
            };

            var listResponse = await _s3Client.ListObjectsV2Async(listRequest, cancellationToken);

            if (listResponse.S3Objects.Count != 1)
                return null;

            var obj = listResponse.S3Objects[0];

            return new Models.FileInfo
            {
                PathName = removePrefix(obj.Key),
                Size = obj.Size,
            };
        }

        public async Task<bool> ExistsAsync(string remotePathName, CancellationToken cancellationToken)
        {
            var listRequest = new ListObjectsV2Request
            {
                BucketName = _bucketName,
                Prefix = remotePathName,
                MaxKeys = 1,
            };

            var listResponse = await _s3Client.ListObjectsV2Async(listRequest, cancellationToken);

            return listResponse.S3Objects.Count > 0;
        }

        #endregion IStorage implementation

        #region IDisposable implementation

        public void Dispose()
        {
            if(_s3Client != null)
            {
                _s3Client.Dispose();
                _s3Client = null;
            }
        }

        #endregion IDisposable implementation
    }
}
