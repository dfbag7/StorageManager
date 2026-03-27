using System;
using System.IO;
using System.Threading;
using Microsoft.Extensions.Configuration;

using Xunit;
using FluentAssertions;

using StorageManager.Core.Storage;
using StorageManager.Core.Tests.Utils;

namespace StorageManager.Core.Tests
{
    public class S3StorageTests : IDisposable
    {
        // Using app secrets to storage AWS credentials
        // See https://patrickhuber.github.io/2017/07/26/avoid-secrets-in-dot-net-core-tests.html
        // and https://docs.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-3.1&tabs=windows
        private IConfiguration config;

        private S3Storage _storage;

        public S3StorageTests()
        {
            var confBuilder = new ConfigurationBuilder()
                .AddUserSecrets<S3StorageTests>();
            config = confBuilder.Build();

            _storage = new S3Storage(config["AWS:ACCESS_KEY_ID"], config["AWS:SECRET_ACCESS_KEY"], config["AWS:BUCKET"], config["AWS:PREFIX"], config["AWS:ENDPOINT"]);
        }

        public void Dispose()
        {
            if(_storage != null)
            {
                _storage.Dispose();
                _storage = null;
            }
        }

        [Fact]
        public async void PutAndGetFileWorks()
        {
            const string TEST_STRING = "ThIs Is A tEsT";

            using (var tmpDir = TempDirectory.Create())
            {
                string remotePathName = "path/kuku.pdf";
                string localPathName1 = tmpDir.GetTempFile("test.pdf");

                // creating a file for testing
                File.WriteAllText(localPathName1, TEST_STRING);

                var originalFileInfo = new FileInfo(localPathName1);

                // the file should not exist in the storage
                var exists1 = await _storage.ExistsAsync(remotePathName, CancellationToken.None);
                exists1.Should().BeFalse();

                // uploading the testing file 
                await _storage.PutFileAsync(localPathName1, remotePathName, CancellationToken.None);

                // checking if the file exists
                var exists2 = await _storage.ExistsAsync(remotePathName, CancellationToken.None);
                exists2.Should().BeTrue();

                // getting info about the uploaded testing file
                var fileInfo1 = await _storage.GetFileInfoAsync(remotePathName, CancellationToken.None);

                fileInfo1.PathName.Should().Be(remotePathName);
                fileInfo1.Size.Should().Be(originalFileInfo.Length);

                // downloading the testing file back again
                var localPathName2 = tmpDir.GetTempFile("downloaded.pdf");
                await _storage.GetFileAsync(remotePathName, localPathName2, CancellationToken.None);

                // checking if the downloaded file is the same as we've uploaded
                File.ReadAllText(localPathName2).Should().Be(TEST_STRING);

                // deleting the uploaded testing file
                await _storage.DeleteAsync(remotePathName, CancellationToken.None);

                var fileInfo2 = await _storage.GetFileInfoAsync(remotePathName, CancellationToken.None);

                fileInfo2.Should().BeNull();

                Assert.Null(fileInfo2);

                var exists3 = await _storage.ExistsAsync(remotePathName, CancellationToken.None);
                exists3.Should().BeFalse();
            }
        }
    }
}
