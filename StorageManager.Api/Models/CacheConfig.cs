namespace StorageManager.Api.Models
{
    internal class CacheConfig
    {
        public string BasePath { get; set; }
        public string RedisConnectionString { get; set; }
        public long MaxSizeMegabytes { get; set; }
    }
}
