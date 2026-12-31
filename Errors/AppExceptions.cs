namespace RanaPdfTool.Errors;

/// <summary>Invalid command-line usage. Maps to exit code 2.</summary>
public sealed class UsageException(string message) : Exception(message);

/// <summary>An expected runtime/business failure. Maps to exit code 1 and never prints a stack by default.</summary>
public class OperationException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>A conflict with an existing output that must abort the transaction.</summary>
public sealed class OutputConflictException(string message) : OperationException(message);

/// <summary>The PDF needs a password or the supplied password is invalid.</summary>
public sealed class PdfPasswordException(string message, Exception? innerException = null)
    : OperationException(message, innerException);

/// <summary>A single image costs more than the whole configured memory budget.</summary>
public sealed class MemoryBudgetExceededException(long requiredBytes, long budgetBytes)
    : OperationException($"Image requires {requiredBytes} bytes but the memory budget is {budgetBytes} bytes.")
{
    public long RequiredBytes { get; } = requiredBytes;
    public long BudgetBytes { get; } = budgetBytes;
}
