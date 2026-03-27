using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Xunit;
using FluentAssertions;
using NSubstitute;

using StorageManager.Core.Storage;
using StorageManager.Core.Tests.Utils;

namespace StorageManager.Core.Tests
{
    public class CacheTests : IDisposable
    {
        private Cache _cache;
        private IStorage _underlyingStorage;
        private ITempDirectory _tmpDir;

        public CacheTests()
        {
            _tmpDir = TempDirectory.Create();

            _underlyingStorage = Substitute.For<IStorage>();

            _cache = new Cache(_underlyingStorage, Path.Combine(_tmpDir.Name, "cacheRoot"), "tracker.local:6379", 25, null, CancellationToken.None);
        }

        public void Dispose()
        {
            _tmpDir.Dispose();
        }

        [Fact]
        public void CheckoutForReadWorks()
        {
            string remotePathName = @"1/original.ai";

            _underlyingStorage.GetFileAsync(remotePathName, Arg.Do<string>(x =>
            {
                // Just create an empty file
                var stream = File.Create(x);
                stream.Close();
                stream.Dispose();
            }), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(Task.CompletedTask);

            var tempFile = AsyncHelper.RunSync(() => _cache.CheckoutForReadAsync(remotePathName, CancellationToken.None));

            File.Exists(tempFile).Should().BeTrue();

            AsyncHelper.RunSync(() => _cache.CheckinForReadAsync(remotePathName, tempFile, CancellationToken.None));

            File.Exists(tempFile).Should().BeFalse();
        }

        [Fact]
        public void CheckoutForWriteWorks()
        {
            using (var tmpDir = TempDirectory.Create())
            {
                string remotePathName = @"1/original.pdf";
                string localPathName = tmpDir.GetTempFile("test.pdf");

                _underlyingStorage.GetFileAsync(remotePathName, Arg.Do<string>(x =>
                {
                    // Just create an empty file
                    var stream = File.Create(x);
                    stream.Close();
                    stream.Dispose();
                }), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(Task.CompletedTask);

                AsyncHelper.RunSync(() => _cache.CheckoutForWriteAsync(remotePathName, localPathName, CancellationToken.None));

                File.Exists(localPathName).Should().BeTrue();

                AsyncHelper.RunSync(() => _cache.CheckinForWriteAsync(remotePathName, localPathName, CancellationToken.None));
            }
        }

        [Fact]
        public void CopyFileNotInCacheWorks()
        {
            var sourceRemoteFile = @"1/original.ai";
            var destinationRemoteFile = @"1/original.pdf";

            _underlyingStorage.CopyAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(Task.CompletedTask);

            _underlyingStorage.ExistsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

            AsyncHelper.RunSync(() => _cache.CopyAsync(sourceRemoteFile, destinationRemoteFile, CancellationToken.None));
        }

        [Fact]
        public void CancelBeforeCheckoutForReadStartedThrows()
        {
            string remotePathName = @"1/original.ai";

            _underlyingStorage.GetFileAsync(remotePathName, Arg.Do<string>(x =>
            {
                // Create an empty file
                var stream = File.Create(x);
                stream.Close();
                stream.Dispose();
            }), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(Task.CompletedTask);

            using(var cts = new CancellationTokenSource())
            {
                var token = cts.Token;
                cts.Cancel();

                // Call checkout with already cancelled token
                Action act = () => AsyncHelper.RunSync(() => _cache.CheckoutForReadAsync(remotePathName, token));

                act.Should().Throw<OperationCanceledException>();
            }
        }

        [Fact]
        public void CancelAfaterCheckoutForReadStartedThrows()
        {
            string remotePathName = @"1/original.ai";

            using (var cts = new CancellationTokenSource())
            {
                _underlyingStorage.GetFileAsync(remotePathName, Arg.Do<string>(x =>
                {
                    // Create an empty file
                    var stream = File.Create(x);
                    stream.Close();
                    stream.Dispose();

                    cts.Cancel(); // Request cancel in the middle of operation

                }), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(Task.CompletedTask);

                Action act = () => AsyncHelper.RunSync(() => _cache.CheckoutForReadAsync(remotePathName, cts.Token));

                act.Should().Throw<OperationCanceledException>();
            }
        }
    }
}
