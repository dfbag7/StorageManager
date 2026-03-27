using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;

namespace StorageManager.Api.Models
{
    public class StorageConfig
    {
        private const string STORAGE_TYPE_S3 = "s3";
        private const string STORAGE_TYPE_LOCAL = "local";

        private Dictionary<string, IStorageConfig> _storages = new Dictionary<string, IStorageConfig>();

        public StorageConfig(IConfiguration config)
        {
            foreach (var section in config.GetChildren())
            {
                if (!section.Key.StartsWith("_"))
                {
                    var storageType = section.GetValue<string>("type", STORAGE_TYPE_S3); // assume "s3" type by default

                    if(storageType.Equals(STORAGE_TYPE_S3, StringComparison.InvariantCultureIgnoreCase))
                    {
                        _storages.Add(section.Key, section.Get<S3StorageConfig>());
                    }
                    else if(storageType.Equals(STORAGE_TYPE_LOCAL, StringComparison.InvariantCultureIgnoreCase))
                    {
                        _storages.Add(section.Key, section.Get<LocalStorageConfig>());
                    }
                }
            }
        }

        public IStorageConfig Get(string aName)
        {
            var result = _storages.GetValueOrDefault(aName);
            if (result == null)
            {
                throw new ArgumentException($"An invalid storage name specified: '{aName}'", "aName");
            }

            return result;
        }
    }
}
