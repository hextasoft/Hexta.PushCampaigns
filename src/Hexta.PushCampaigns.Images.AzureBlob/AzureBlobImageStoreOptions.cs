using Azure.Storage.Blobs;
using Hexta.PushCampaigns.Images.Internal;

namespace Hexta.PushCampaigns.Images.AzureBlob;

/// <summary>
/// Where uploaded campaign pictures are kept in Azure Blob Storage. Checked when the application starts. The connection
/// string is never logged.
/// </summary>
public sealed class AzureBlobImageStoreOptions
{
    /// <summary>The default configuration section name: "PushCampaigns:Images:AzureBlob".</summary>
    public const string SectionName = "PushCampaigns:Images:AzureBlob";

    /// <summary>
    /// The storage account's connection string. Required unless <see cref="ContainerClient"/> is set. This is a secret:
    /// supply it from a secret store or an environment variable, never from a file committed to source control.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>The container. Required unless <see cref="ContainerClient"/> is set; it must exist already.</summary>
    public string? Container { get; set; }

    /// <summary>
    /// The container's public https address (a CDN, or a container with anonymous blob access), for example
    /// "https://example.blob.core.windows.net/pictures/". The key is added to it. Null keeps the container private and
    /// gives each send a signed address (SAS).
    /// </summary>
    public Uri? PublicBaseUrl { get; set; }

    /// <summary>
    /// The folder pictures are kept in. Default "push-campaigns". Only pictures in it get signed addresses, so nothing
    /// else in the container can be reached through a campaign. If you change it, pictures under the old one are no
    /// longer signed.
    /// </summary>
    public string KeyPrefix { get; set; } = ImageStoreRules.DefaultKeyPrefix;

    /// <summary>How many days a signed address works. 1 to 7, default 7.</summary>
    public int SignedUrlDays { get; set; } = ImageStoreRules.MaxSignedUrlDays;

    /// <summary>
    /// Asks the storage at start-up whether the container is there, and stops the application with a
    /// <see cref="Hexta.PushCampaigns.Campaigns.PushImageStoreException"/> when it isn't, the credentials are refused or the
    /// storage can't be reached. Default false, so a short outage of the storage can't keep the application from starting.
    /// </summary>
    public bool CheckOnStart { get; set; }

    /// <summary>
    /// Your own container client, set in code, instead of <see cref="ConnectionString"/> and <see cref="Container"/>: for
    /// example one with a managed identity (<c>new BlobContainerClient(uri, new DefaultAzureCredential())</c>). For signed
    /// addresses the identity also needs the "Storage Blob Delegator" role on the storage account.
    /// </summary>
    public BlobContainerClient? ContainerClient { get; set; }
}
