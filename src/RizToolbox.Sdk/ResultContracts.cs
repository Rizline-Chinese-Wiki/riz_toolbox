using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace RizToolbox.Sdk;

/// <summary>Stable numeric codes. Consumers must handle Unknown and future numeric values.</summary>
public enum ErrorCode
{
    Unknown = 0,
    InvalidArgument = 1,
    SdkIncompatible = 2,
    CapabilityUnavailable = 3,
    UnsupportedBuild = 4,
    UnsupportedSignature = 5,
    TargetExpired = 6,
    ScopeExpired = 7,
    WrongThread = 8,
    QueueFull = 9,
    Cancelled = 10,
    TimedOut = 11,
    DependencyUnsatisfied = 12,
    MigrationFailed = 13,
    MutationNotSupported = 14,
    Conflict = 15,
    ObservationUnavailable = 16,
    NotReady = 17,
    OperationUnsupported = 18,
    InvalidGameState = 19,
    TargetMissing = 20,
    AmbiguousTarget = 21,
    ResourceLoadFailed = 22,
    NavigationUnavailable = 23,
    ContentInvalid = 24,
    ConfigInvalid = 25,
    QuotaExceeded = 26,
    ServiceUnavailable = 27,
    InternalError = 28,
    ContractIdentityMismatch = 29,
    UnsupportedContract = 30,
    ServiceCallCycle = 31,
    ServiceCallDepthExceeded = 32,
    ServicePayloadTooLarge = 33,
    ServiceRequestRejected = 34,
    ServiceProviderFailed = 35,
    TargetTypeMismatch = 36,
    TargetGenerationExhausted = 37,
    MutationReentrancy = 38,
    MutationWriteFailed = 39,
    DependencyCycle = 40
}

public static class ErrorCodes
{
    /// <summary>Does not reinterpret messages. Unknown numeric values degrade to Unknown.</summary>
    public static ErrorCode Normalize(ErrorCode code) => Enum.IsDefined(typeof(ErrorCode), code) ? code : ErrorCode.Unknown;
    internal static OperationError RequireError(OperationError? error)
    {
        if (error is null) throw new ArgumentNullException(nameof(error));
        if (string.IsNullOrWhiteSpace(error.Message)) throw new ArgumentException("A structured failure requires a message.", nameof(error));
        return error;
    }
}

/// <summary>No exception/native pointer is part of this portable error. Retryable is a hint, not a retry instruction.</summary>
public sealed record OperationError(
    ErrorCode Code, string Message, string? CapabilityId = null, string? TargetId = null, bool Retryable = false)
{
    public ErrorCode KnownCode => ErrorCodes.Normalize(Code);
}

/// <summary>Thrown only by an explicit OrThrow call. Error retains the provider's structured failure.</summary>
public sealed class OperationFailedException : InvalidOperationException
{
    public OperationError Error { get; }
    internal OperationFailedException(OperationError error) : base(error.Message) => Error = error;
}

/// <summary>A completed operation without a return value.</summary>
[JsonConverter(typeof(ResultJsonConverter))]
public sealed class Result
{
    [MemberNotNullWhen(false, nameof(Error))]
    public bool Success => Error is null;
    public OperationError? Error { get; }

    private Result(OperationError? error) => Error = error;
    public static Result Ok() => new(null);
    public static Result Fail(OperationError error) => new(ErrorCodes.RequireError(error));
    public static Result Fail(ErrorCode code, string message, string? capabilityId = null, string? targetId = null, bool retryable = false)
        => Fail(new(code, message, capabilityId, targetId, retryable));

    /// <summary>Stop setup on a required failure. For optional work, inspect Success and Error instead.</summary>
    public void OrThrow()
    {
        if (Error is { } error) throw new OperationFailedException(error);
    }
}

/// <summary>A successful value may be null. Only a failure has an Error.</summary>
[JsonConverter(typeof(ResultJsonConverter))]
public sealed class Result<T>
{
    [MemberNotNullWhen(false, nameof(Error))]
    public bool Success => Error is null;
    public T? Value { get; }
    public OperationError? Error { get; }

    private Result(T? value, OperationError? error) => (Value, Error) = (value, error);
    public static Result<T> Ok(T value) => new(value, null);
    public static Result<T> Fail(OperationError error) => new(default, ErrorCodes.RequireError(error));
    public static Result<T> Fail(ErrorCode code, string message, string? capabilityId = null, string? targetId = null, bool retryable = false)
        => Fail(new(code, message, capabilityId, targetId, retryable));

    /// <summary>Return the declared value, including a successful null. Throws OperationFailedException on failure.</summary>
    public T OrThrow() => Success ? Value! : throw new OperationFailedException(Error);
}
