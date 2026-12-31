using Spectre.Console.Cli;

using RanaPdfTool.Utils;

namespace RanaPdfTool.Errors;

public static class ErrorClassifier
{
    public static int Classify(Exception exception)
        => exception switch
        {
            OperationCanceledException => 130,
            UsageException => 2,
            CommandParseException => 2,
            CommandRuntimeException => 2,
            CommandTemplateException => 2,
            _ => 1
        };

    public static bool IsUnexpected(Exception exception)
        => exception is not (OperationCanceledException or UsageException or OperationException
            or CommandParseException or CommandRuntimeException or CommandTemplateException);

    public static string Describe(Exception exception)
    {
        string message = exception switch
        {
            OperationCanceledException => "Operation cancelled.",
            _ => string.IsNullOrWhiteSpace(exception.Message) ? "The command could not be completed." : exception.Message
        };
        return PathHelper.SanitizeForDisplay(message).Replace('\r', ' ').Replace('\n', ' ');
    }
}
