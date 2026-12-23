namespace Ligare.Core.Services;

public sealed class ValidationException(string message, string field) : Exception(message)
{
    public string Field { get; } = field;
}
