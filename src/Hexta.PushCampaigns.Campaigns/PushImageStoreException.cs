namespace Hexta.PushCampaigns.Campaigns;

/// <summary>Why a picture store could not do its work (<see cref="PushImageStoreException.Reason"/>).</summary>
public enum PushImageStoreErrorReason
{
    /// <summary>Something else; see the message, <see cref="PushImageStoreException.ErrorCode"/> and the inner exception.</summary>
    Unknown = 0,

    /// <summary>The bucket, container or folder doesn't exist.</summary>
    StorageNotFound = 1,

    /// <summary>The storage refused the credentials, or they may not do this.</summary>
    AccessDenied = 2,

    /// <summary>The storage could not be reached, is busy or has an outage. Trying again later may work.</summary>
    Unavailable = 3,
}

/// <summary>
/// The picture storage failed. The S3 and Azure Blob stores throw it for every storage problem, so an application handles
/// one type whichever storage it uses; a store of your own can throw it too. The message says what to correct and never
/// holds keys or connection strings. Settings that are missing or wrong are reported at start-up instead, as an
/// <c>OptionsValidationException</c>.
/// </summary>
public sealed class PushImageStoreException : Exception
{
    /// <summary>Creates the exception.</summary>
    public PushImageStoreException()
        : this("The picture storage failed.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">What went wrong and what to correct. Never put secrets in it: it is logged.</param>
    public PushImageStoreException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and its cause.</summary>
    /// <param name="message">What went wrong and what to correct. Never put secrets in it: it is logged.</param>
    /// <param name="innerException">The storage SDK's own error.</param>
    public PushImageStoreException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception with a reason, a message and its cause.</summary>
    /// <param name="reason">The kind of problem.</param>
    /// <param name="message">What went wrong and what to correct. Never put secrets in it: it is logged.</param>
    /// <param name="innerException">The storage SDK's own error, if there is one.</param>
    public PushImageStoreException(PushImageStoreErrorReason reason, string message, Exception? innerException = null)
        : base(message, innerException) => Reason = reason;

    /// <summary>The kind of problem; <see cref="PushImageStoreErrorReason.Unknown"/> unless said otherwise.</summary>
    public PushImageStoreErrorReason Reason { get; }

    /// <summary>The store it came from, "S3" or "AzureBlob"; null when a store of your own doesn't say.</summary>
    public string? Store { get; init; }

    /// <summary>The storage's own error code, for example "NoSuchBucket" or "ContainerNotFound", when it gave one.</summary>
    public string? ErrorCode { get; init; }
}
