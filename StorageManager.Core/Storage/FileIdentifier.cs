using System;
using System.Collections.Generic;
using System.Text;

using StorageManager.Core.Utils;

namespace StorageManager.Core.Storage
{
    internal class FileIdentifier
    {
        private string _cacheKey;
        private string _lastAccessKey;
        private string _fileChangedKey;

        public FileIdentifier(string remotePathName)
        {
            PathName = remotePathName;
        }

        public string PathName { get; private set; }

        public string CacheKey
        {
            get
            {
                if(String.IsNullOrEmpty(_cacheKey))
                {
                    _cacheKey = PathName.Sha1();
                }

                return _cacheKey;
            }
        }

        // this key will contain UTC timestamp of the last access to the file
        public string LastAccessKey
        {
            get
            {
                if(String.IsNullOrEmpty(_lastAccessKey))
                {
                    _lastAccessKey = MakeLastAccessKey(CacheKey);
                }

                return _lastAccessKey;
            }
        }

        // if this key exists then the file was changed in the cache
        // and should be uploaded to the cloud (or is being uploaded now)
        public string FileChangedKey
        {
            get
            {
                if(String.IsNullOrEmpty(_fileChangedKey))
                {
                    _fileChangedKey = MakeFileChangedKey(CacheKey);
                }

                return _fileChangedKey;
            }
        }

        public static string MakeLastAccessKey(string cacheKey)
        {
            return "sm:" + cacheKey + ":lastAccess";
        }

        public static string MakeFileChangedKey(string cacheKey)
        {
            return "sm:" + cacheKey + ":changed";
        }
    }
}
