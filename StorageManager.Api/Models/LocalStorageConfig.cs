using System;

namespace StorageManager.Api.Models
{
    class LocalStorageConfig : IStorageConfig
    {
        public string RootPath { get; set; }
    }
}
