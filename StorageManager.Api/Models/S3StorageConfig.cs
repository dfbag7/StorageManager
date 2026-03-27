using System;

namespace StorageManager.Api.Models
{
    class S3StorageConfig : IStorageConfig
    {
        public string SecretKey { get; set; }
        public string AccessKey { get; set; }
        public string Endpoint { get; set; }
        public string BucketName { get; set; }
        public string Prefix { get; set; }
    }
}
