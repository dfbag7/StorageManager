using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace StorageManager.Core.Utils
{
    public static class Extensions
    {
        public static string Sha1(this string s)
        {
            using(var sha1 = SHA1.Create())
            {
                byte[] hashBytes = sha1.ComputeHash(Encoding.UTF8.GetBytes(s));

                return hashBytes.ToHexString();
            }
        }

        public static string ToHexString(this byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach(byte b in bytes)
            {
                sb.Append(b.ToString("x2"));
            }

            return sb.ToString();
        }

        public static long ToUnixTimestamp(this DateTime value)
        {
            return (new DateTimeOffset(value)).ToUnixTimeSeconds();
        }

        public static DateTime FromUnixTimestamp(long unixTimestamp)
        {
            return DateTimeOffset.FromUnixTimeSeconds(unixTimestamp).DateTime;
        }

        public static long GetLengthOrZero(this FileInfo fileInfo)
        {
            var result = 0L;

            try
            {
                result = fileInfo.Length;
            }
            catch(FileNotFoundException)
            {
                // ignore the exception
            }

            return result;
        }
    }
}
