using System;
using System.Collections.Generic;
using System.Text;

namespace StorageManager.Core.Storage
{
    public class DisposingEventArgs : EventArgs
    {
        public bool Disposing { get; set; }
    }
}
