using Google.Apis.Auth.OAuth2;

namespace Hexta.PushCampaigns.Firebase;

/// <summary>
/// Firebase Cloud Messaging settings. Exactly one credential source must be set: <see cref="CredentialJson"/>,
/// <see cref="CredentialFile"/>, <see cref="UseApplicationDefaultCredentials"/> or <see cref="Credential"/>
/// (or a FirebaseApp passed to <c>AddFirebase</c>). Checked when the application starts. Credentials are never logged.
/// </summary>
public sealed class FirebasePushOptions
{
    /// <summary>The default configuration section name: "PushCampaigns:Firebase".</summary>
    public const string SectionName = "PushCampaigns:Firebase";

    /// <summary>The Firebase (Google Cloud) project id. Optional when the credential contains it.</summary>
    public string? ProjectId { get; set; }

    /// <summary>
    /// A service-account key as JSON, or base64 of the JSON (handy in environment variables). This is a secret:
    /// supply it from a secret store or an environment variable, never from a file committed to source control.
    /// </summary>
    public string? CredentialJson { get; set; }

    /// <summary>The path of a service-account key file.</summary>
    public string? CredentialFile { get; set; }

    /// <summary>
    /// Use Application Default Credentials: the GOOGLE_APPLICATION_CREDENTIALS variable, workload identity on Google
    /// Cloud, or the gcloud CLI login on a developer machine.
    /// </summary>
    public bool UseApplicationDefaultCredentials { get; set; }

    /// <summary>A credential created in code, for example from a secret manager client. Not read from configuration.</summary>
    public GoogleCredential? Credential { get; set; }

    /// <summary>
    /// Validate messages with Firebase without delivering them (validate-only sends). For tests and staging: no device
    /// receives anything, but Firebase still checks each message, key and token as for a real send. A good message
    /// reports success with a message id; a refused one gets the same error as a real send, so a token Firebase says
    /// is not registered is still reported with <c>ShouldRemoveToken</c> (and campaigns mark that device inactive).
    /// </summary>
    public bool DryRun { get; set; }

    /// <summary>
    /// Asks Firebase, before the application starts, to check a message without delivering it. The application then stops
    /// at start-up when the key is refused, it may not send, or Firebase can't be reached within 30 seconds. It can't tell
    /// whether the devices belong to the key's project. Default false, so a short outage can't keep the application from starting.
    /// </summary>
    public bool CheckOnStart { get; set; }
}
