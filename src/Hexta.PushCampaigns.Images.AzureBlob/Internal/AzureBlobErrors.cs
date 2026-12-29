using Azure;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.Internal;

namespace Hexta.PushCampaigns.Images.AzureBlob.Internal;

/// <summary>Turns the Azure SDK's errors into <see cref="PushImageStoreException"/>, with messages that name the setting to correct.</summary>
internal static class AzureBlobErrors
{
    private const string Section = AzureBlobImageStoreOptions.SectionName;

    /// <summary>The storage's error, or null when it is not one (a programming mistake keeps its own type).</summary>
    public static PushImageStoreException? From(Exception error)
    {
        // After several tries the SDK gives every try's error together; the last one says how things are now.
        var cause = error is AggregateException { InnerExceptions: { Count: > 0 } all } ? all[^1] : error;
        if (cause is RequestFailedException { Status: > 0 } failed)
        {
            return FromAnswer(failed.ErrorCode, failed.Status, error);
        }

        // By name, because these types come from Azure.Core or from the application's own Azure.Identity, depending on versions.
        if (cause.GetType().Namespace == "Azure.Identity")
        {
            return New(
                PushImageStoreErrorReason.AccessDenied,
                "Azure gave no token for the identity in ContainerClient. Check the managed identity or the sign-in it uses.",
                null,
                error);
        }

        return cause is RequestFailedException || ImageStoreFailures.IsConnectionProblem(cause) ? Unavailable(error) : null;
    }

    public static PushImageStoreException Unavailable(Exception error) => New(
        PushImageStoreErrorReason.Unavailable,
        $"Azure Blob Storage could not be reached. Check the network and the account name in {Section}:ConnectionString (or your ContainerClient's address).",
        null,
        error);

    private static PushImageStoreException FromAnswer(string? code, int status, Exception error) => code switch
    {
        "ContainerNotFound" => New(
            PushImageStoreErrorReason.StorageNotFound,
            $"The Azure container was not found. Create it, or correct {Section}:Container (or your ContainerClient's address).",
            code,
            error),
        "InvalidResourceName" => New(
            PushImageStoreErrorReason.StorageNotFound,
            $"That is not a valid Azure container name. Correct {Section}:Container (or your ContainerClient's address).",
            code,
            error),
        "AuthenticationFailed" or "InvalidAuthenticationInfo" => New(
            PushImageStoreErrorReason.AccessDenied,
            $"Azure refused the credentials. Correct the key in {Section}:ConnectionString (or your ContainerClient's identity), and check the server's clock.",
            code,
            error),
        _ when status is 401 or 403 => New(
            PushImageStoreErrorReason.AccessDenied,
            "Azure refused access to the container. A managed identity needs the role Storage Blob Data Contributor and, for signed addresses, Storage Blob Delegator; also check the storage account's firewall.",
            code,
            error),
        _ when ImageStoreFailures.IsUnavailable(status) => New(
            PushImageStoreErrorReason.Unavailable,
            "Azure Blob Storage is busy or has an outage. Try again later.",
            code,
            error),
        _ => New(PushImageStoreErrorReason.Unknown, $"Azure Blob Storage refused the request ({code ?? "no code"}, HTTP {status}).", code, error),
    };

    private static PushImageStoreException New(PushImageStoreErrorReason reason, string message, string? code, Exception error) =>
        new(reason, message, error) { Store = "AzureBlob", ErrorCode = code };
}
