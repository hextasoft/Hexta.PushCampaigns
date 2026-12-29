using Amazon.S3;
using Hexta.PushCampaigns.Images.Internal;

namespace Hexta.PushCampaigns.Images.S3;

/// <summary>
/// Where uploaded campaign pictures are kept in Amazon S3, MinIO, Cloudflare R2 or other S3-compatible storage. Checked
/// when the application starts. Keys are never logged.
/// </summary>
public sealed class S3ImageStoreOptions
{
    /// <summary>The default configuration section name: "PushCampaigns:Images:S3".</summary>
    public const string SectionName = "PushCampaigns:Images:S3";

    /// <summary>The bucket. Required; it must exist already.</summary>
    public string? Bucket { get; set; }

    /// <summary>
    /// The region, for example "ap-south-1". Null uses the usual AWS settings (<c>AWS_REGION</c>, the profile). With
    /// <see cref="ServiceUrl"/> it is only the name requests are signed with, and is rarely needed.
    /// </summary>
    public string? Region { get; set; }

    /// <summary>
    /// The storage's address when it isn't Amazon S3: "https://minio.example.com" or
    /// "https://&lt;account id&gt;.r2.cloudflarestorage.com". Null for Amazon S3. An http address (a private network) needs
    /// <see cref="PublicBaseUrl"/>, because phones download pictures over https only.
    /// </summary>
    public Uri? ServiceUrl { get; set; }

    /// <summary>Puts the bucket in the path instead of the host name. MinIO normally needs it. Default false.</summary>
    public bool ForcePathStyle { get; set; }

    /// <summary>
    /// The access key. Null, with <see cref="SecretKey"/>, uses the usual AWS credentials (environment, profile, IAM role).
    /// </summary>
    public string? AccessKey { get; set; }

    /// <summary>
    /// The secret key. This is a secret: supply it from a secret store or an environment variable, never from a file
    /// committed to source control.
    /// </summary>
    public string? SecretKey { get; set; }

    /// <summary>
    /// The public https address of the bucket (a CDN, a custom domain, a public bucket), for example
    /// "https://cdn.example.com/". The key is added to it. Null keeps the bucket private and gives each send a signed
    /// address.
    /// </summary>
    public Uri? PublicBaseUrl { get; set; }

    /// <summary>
    /// The folder pictures are kept in. Default "push-campaigns". Only pictures in it get signed addresses, so nothing
    /// else in the bucket can be reached through a campaign. If you change it, pictures under the old one are no longer signed.
    /// </summary>
    public string KeyPrefix { get; set; } = ImageStoreRules.DefaultKeyPrefix;

    /// <summary>How many days a signed address works. 1 to 7 (the most S3 allows), default 7.</summary>
    public int SignedUrlDays { get; set; } = ImageStoreRules.MaxSignedUrlDays;

    /// <summary>
    /// Asks the storage at start-up whether the bucket is there, and stops the application with a
    /// <see cref="Hexta.PushCampaigns.Campaigns.PushImageStoreException"/> when it isn't, the keys are refused or the
    /// storage can't be reached. Default false, so a short outage of the storage can't keep the application from starting.
    /// </summary>
    public bool CheckOnStart { get; set; }

    /// <summary>
    /// Your own client, set in code, instead of one made from <see cref="Region"/>, <see cref="ServiceUrl"/>,
    /// <see cref="ForcePathStyle"/>, <see cref="AccessKey"/> and <see cref="SecretKey"/>. You dispose it.
    /// </summary>
    public IAmazonS3? Client { get; set; }
}
