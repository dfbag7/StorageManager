using Amazon.S3.Model;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace StorageManager.Core.Storage
{
    class CachedResponseStream : Stream, IDisposable
    {
        private Stream _responseStream;
        private GetObjectResponse _response;

        public CachedResponseStream(GetObjectResponse response)
        {
            _response = response;
            _responseStream = _response.ResponseStream;
        }

        #region IDisposable implementation

        protected override void Dispose(bool disposing)
        {
            if(_responseStream != null)
            {
                _responseStream.Dispose();
                _responseStream = null;
            }

            if(_response != null)
            {
                _response.Dispose();
                _response = null;
            }

            base.Dispose(disposing);
        }

        #endregion IDisposable implementation

        #region Stream implementation

        public override bool CanRead => _responseStream.CanRead;

        public override bool CanSeek => _responseStream.CanSeek;

        public override bool CanWrite => _responseStream.CanWrite;

        public override long Length => _responseStream.Length;

        public override long Position { 
            get => _responseStream.Position; 
            set => _responseStream.Position = value; 
        }

        public override void Flush() => _responseStream.Flush();

        public override int Read(byte[] buffer, int offset, int count)
        {
            return _responseStream.Read(buffer, offset, count);
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            return _responseStream.Seek(offset, origin);
        }

        public override void SetLength(long value)
        {
            _responseStream.SetLength(value);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            _responseStream.Write(buffer, offset, count);
        }

        #endregion Stream implementation
    }
}
