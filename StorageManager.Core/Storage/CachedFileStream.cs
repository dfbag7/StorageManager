using System;
using System.IO;

namespace StorageManager.Core.Storage
{
    class CachedFileStream : FileStream
    {
        private bool _isDisposed;

        public event EventHandler<DisposingEventArgs> OnDisposed;
        public event EventHandler<DisposingEventArgs> OnDisposing;

        public CachedFileStream(string tempLinkPathName) : base(tempLinkPathName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)
        {
        }

        override protected void Dispose(bool disposing)
        {
            OnDisposing?.Invoke(this, new DisposingEventArgs { Disposing = disposing });

            base.Dispose(disposing);

            if (!_isDisposed)
            {
                OnDisposed?.Invoke(this, new DisposingEventArgs { Disposing = disposing });

                _isDisposed = true;
            }
        }
    }
}
