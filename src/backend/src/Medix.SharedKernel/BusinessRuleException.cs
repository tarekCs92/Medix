namespace Medix.SharedKernel;

/// <summary>
/// Expected business failure raised where a <see cref="Result"/> cannot be returned (cross-module guards, locks).
/// The host turns it into a normal error response, never into a 500.
/// </summary>
public sealed class BusinessRuleException(Error error) : Exception(error.Message)
{
    public Error Error { get; } = error;
}
