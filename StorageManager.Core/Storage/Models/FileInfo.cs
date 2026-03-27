using System;
using System.Collections.Generic;
using System.Text;

namespace StorageManager.Core.Storage.Models
{
    public class FileInfo
    {
        public string PathName { get; set; }
        public string MimeType { get; set; }
        public long Size { get; set; }
    }
}
