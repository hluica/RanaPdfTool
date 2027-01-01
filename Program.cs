using System.Reflection;
using System.Text;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.IO;

using RanaPdfTool.Commands;
using RanaPdfTool.Errors;
using RanaPdfTool.Infrastructure;
using RanaPdfTool.Output;
using RanaPdfTool.Services;
using RanaPdfTool.Services.Interfaces;
using RanaPdfTool.Utils;

using Spectre.Console;
using Spectre.Console.Cli;

namespace RanaPdfTool;

public static class Program
{
    private static readonly RecyclableMemoryStreamManager.Options RmsOptions = new()
    {
        BlockSize = 131072,
        LargeBufferMultiple = 1048576,
        MaximumBufferSize = 134217728,
        MaximumSmallPoolFreeBytes = 64L * 1024 * 1024,
        MaximumLargePoolFreeBytes = 128L * 1024 * 1024,
        GenerateCallStacks = false
    };

    public static async Task<int> Main(string[] args)
    {
        bool outputIsTerminal = !Console.IsOutputRedirected;
        bool errorIsTerminal = !Console.IsErrorRedirected;
        bool outputUsesColor = ConsoleOutputCapabilities.DetectForStdout();
        bool errorUsesColor = ConsoleOutputCapabilities.DetectForStderr();
        IAnsiConsole stdout = ConsoleOutputFactory.Create(
            Console.Out,
            outputUsesColor,
            outputIsTerminal,
            outputIsTerminal ? null : 8192);
        IAnsiConsole stderr = ConsoleOutputFactory.Create(
            Console.Error,
            errorUsesColor,
            errorIsTerminal,
            errorIsTerminal ? null : 8192);
        IProgressUi progressUi = ProgressUiFactory.CreateForStdout(
            Console.Out,
            outputIsTerminal,
            outputUsesColor,
            GetTerminalWidth());
        var output = new ConsoleCommandOutput(stdout, stderr, progressUi);
        bool verbose = args.Contains("--verbose", StringComparer.Ordinal);
        bool quiet = args.Contains("--quiet", StringComparer.Ordinal);
        output.Configure(verbose, quiet);

        try
        {
            CliArgumentValidator.Validate(args);
        }
        catch (UsageException ex)
        {
            output.Error(ErrorClassifier.Describe(ex));
            return 2;
        }

        if (args.Length == 1 && args[0] is "-v" or "--version")
        {
            stdout.WriteLine(GetAppVersion());
            return 0;
        }

        var services = new ServiceCollection()
            .AddSingleton(_ => new RecyclableMemoryStreamManager(RmsOptions))
            .AddSingleton<ICommandOutput>(output)
            .AddSingleton<IImageService, ImageService>()
            .AddSingleton<MergeImagePreparer>()
            .AddSingleton<ResizePdfService>()
            .AddSingleton<PdfImageExtractor>()
            .AddSingleton<IPdfService, PdfService>();

        var registrar = new TypeRegistrar(services);
        var app = new CommandApp(registrar);

        app.Configure(config =>
        {
            _ = config.UseStrictParsing()
                .SetApplicationName("RanaPdfTool")
                .SetApplicationVersion(GetAppVersion());

            _ = config.AddCommand<MergeCommand>("merge")
                .WithDescription("Merges images from a folder into a bookmarked PDF.");
            _ = config.AddCommand<ResizeCommand>("resize")
                .WithDescription("Resizes PDF pages to a fixed visible width of 595.276 pt.");
            _ = config.AddCommand<ExtractCommand>("extract")
                .WithDescription("Extracts images drawn on PDF pages.");

            _ = config.SetExceptionHandler((exception, _) =>
            {
                int code = ErrorClassifier.Classify(exception);
                if (code == 130)
                    output.Cancelled("Operation cancelled. No final output was changed.");
                else
                    output.Error(ErrorClassifier.Describe(exception));

                if (code == 1 && verbose && ErrorClassifier.IsUnexpected(exception))
                    output.WriteException(exception);
                return code;
            });
        });

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += handler;
        try
        {
            int code = await app.RunAsync(args, cancellation.Token);
            return code < 0 ? 2 : code;
        }
        catch (Exception ex)
        {
            return ErrorClassifier.Classify(ex) switch
            {
                130 => ReportCancelled(),
                2 => ReportUsage(),
                _ => ReportFailure()
            };
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }

        int ReportCancelled()
        {
            output.Cancelled("Operation cancelled. No final output was changed.");
            return 130;
        }

        int ReportUsage()
        {
            output.Error(ErrorClassifier.Describe(new UsageException("Invalid command line arguments.")));
            return 2;
        }

        int ReportFailure()
        {
            output.Error("The command could not be completed.");
            return 1;
        }
    }

    private static int GetTerminalWidth()
    {
        try
        {
            int width = Console.WindowWidth;
            return width > 0 ? width : 80;
        }
        catch
        {
            return 80;
        }
    }

    private static string GetAppVersion()
    {
        string? version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return !string.IsNullOrWhiteSpace(version) ? version : "5.1.0";
    }
}
