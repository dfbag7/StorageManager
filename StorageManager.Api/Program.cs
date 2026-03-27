using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace StorageManager.Api
{
    public class Program
    {
        private const string RUN_AS_DAEMON_ARG_NAME = "--service";

        private static void logInitialInfo(IHost host, bool isDaemon)
        {
            var logger = host.Services.GetRequiredService<ILogger<Program>>();

            var str = Assembly.GetEntryAssembly().GetCustomAttribute<AssemblyTitleAttribute>()?.Title ?? "StorageManager.Api";
            var version = Assembly.GetEntryAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (String.IsNullOrEmpty(version))
            {
                str += " (no version info)";
            }
            else
            {
                str += $" v{version}";
            }

            str += ": " + (Assembly.GetEntryAssembly().GetCustomAttribute<AssemblyDescriptionAttribute>()?.Description ?? "!!! DEBUG BUILD - NOT FOR PRODUCTION USAGE !!!");

            if(isDaemon)
            {
                str += " run as service";
            }

            logger.LogInformation(str);
        }

        public static void Main(string[] args)
        {
            bool isDaemon = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && args.Contains(RUN_AS_DAEMON_ARG_NAME);
            var webHostArgs = args.Where(arg => String.Compare(arg, RUN_AS_DAEMON_ARG_NAME, true) != 0).ToArray();

            var pathToExe = Process.GetCurrentProcess().MainModule.FileName;
            var pathToContentRoot = Path.GetDirectoryName(pathToExe);

            Directory.SetCurrentDirectory(pathToContentRoot);

            var builder = CreateHostBuilder(webHostArgs)
                .UseContentRoot(pathToContentRoot);

            if(isDaemon)
            {
                builder.UseWindowsService();
            }

            var host = builder.Build();

            logInitialInfo(host, isDaemon);

            host.Run();
        }

        public static IHostBuilder CreateHostBuilder(string[] args)
        {
            return Host.CreateDefaultBuilder(args)
                .ConfigureLogging(logging =>
                {
                    logging.ClearProviders();
                    logging.AddLog4Net();
                })
                .ConfigureAppConfiguration((hostingContext, config) =>
                {
                    config.AddJsonFile("storages.json", optional: false, reloadOnChange: false);
                    config.AddJsonFile("cache.json", optional: false, reloadOnChange: false);
                    config.AddEnvironmentVariables(prefix: "SM_");
                })
                .ConfigureWebHostDefaults(webBuilder =>
                {
                    webBuilder.UseStartup<Startup>();
                });
        }
    }
}
