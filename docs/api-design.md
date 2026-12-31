# Public API design

Status: **implemented: core in phase 2, Firebase package (end of section 6) in phase 3, 24 Nov 2026; Web Push package
(section 6, after Firebase) in phase 6, 1 Dec 2026 ([ADR 0012](adr/0012-web-push-provider.md)); several providers with
per-recipient routing ([ADR 0015](adr/0015-several-providers-and-routing.md)), 1 Dec 2026.** This is the
complete public surface for v1. Nothing outside this document is public. Signatures match the code; XML documentation
is summarised in comments. Differences from the phase 1 proposal are listed in section 9.

Design rules: every public type earns its place (the reason is given under each), no provider SDK types in the core,
every I/O method is `async`, returns `Task<T>` and takes a `CancellationToken`, immutable models, no boolean
overloads, no public mutable fields.

## 1. Summary of public types

**`Hexta.PushCampaigns`** (core package)

| Type | Kind | Why it is public |
|---|---|---|
| `IPushNotificationService` | interface | What applications call; mockable in their tests |
| `PushNotification` | sealed record | The message: content, target, options |
| `PushTarget` | abstract record (closed) | Base of the target types; makes "exactly one target" a type rule |
| `DeviceTarget`, `DeviceListTarget`, `TopicTarget`, `ConditionTarget` | sealed records | One type per kind of target, so invalid combinations can't be built |
| `DeviceToken` | sealed record | A token with the name of the provider that issued it, so one send can reach phones and browsers ([ADR 0015](adr/0015-several-providers-and-routing.md)) |
| `PushPriority` | enum | Delivery priority without provider-specific strings |
| `AndroidPushOptions`, `ApplePushOptions`, `WebPushOptions` | sealed records | Platform settings kept out of the core fields |
| `PushSendResult` | sealed class | Result of one notification: per-recipient outcomes |
| `PushBatchResult` | sealed class | Result of a batch: one `PushSendResult` per notification |
| `PushDelivery` | sealed class | Outcome for one recipient (token, topic or condition) |
| `PushError` | sealed class | What went wrong, in provider-neutral terms |
| `PushErrorCategory` | enum | The error taxonomy (architecture.md section 6) |
| `IPushNotificationProvider` | interface | What provider packages implement |
| `PushProviderCapabilities` | flags enum | What a provider can send to, declared up front |
| `IPushNotificationValidator` | interface | Extra validation rules from providers (FCM limits) and applications |
| `PushCampaignsOptions`, `PushRetryOptions` | sealed classes | Options pattern (must be mutable for configuration binding) |
| `PushCampaignsBuilder` | sealed class | Returned by `AddPushCampaigns()`; providers hang `AddFirebase()` etc. off it |
| `PushCampaignsServiceCollectionExtensions` | static class | `services.AddPushCampaigns()` (namespace `Microsoft.Extensions.DependencyInjection`) |

**`Hexta.PushCampaigns.Firebase`** (provider package)

| Type | Kind | Why it is public |
|---|---|---|
| `FirebasePushOptions` | sealed class | Credentials and FCM settings, bound from configuration |
| `FirebasePushCampaignsBuilderExtensions` | static class | `.AddFirebase(...)` (namespace `Microsoft.Extensions.DependencyInjection`) |

**`Hexta.PushCampaigns.WebPush`** (provider package)

| Type | Kind | Why it is public |
|---|---|---|
| `WebPushProviderOptions` | sealed class | VAPID identity and delivery defaults, bound from configuration |
| `WebPushUrgency` | enum | The four RFC 8030 urgencies, for the default when a notification sets no priority |
| `WebPushSubscription` | sealed record | Builds and reads the device token (the browser's subscription JSON) |
| `VapidKeyPair` | sealed class | Generates the VAPID key pair an application needs once |
| `WebPushCampaignsBuilderExtensions` | static class | `.AddWebPush(...)` (namespace `Microsoft.Extensions.DependencyInjection`) |

24 public types in the core, 2 in the Firebase package, 5 in the Web Push package. Everything else
(`PushNotificationService`, the retry runner, the chunk planner and recipient routing, validators,
`FirebasePushProvider`, the Firebase client holder, `WebPushProvider`, the encryptor, the VAPID signer, mappers, log
messages) is `internal sealed` or `internal static`.

Considered and left out:

- **A provider resolver interface**: several providers are supported since ADR 0015, but routing is by the provider
  name on each recipient plus `PushCampaignsOptions.DefaultProvider`, not by a pluggable resolver or by guessing from
  the token's shape (open question 3 in that ADR).
- **A `Result<T>` / `OneOf` type**: a specific result class per operation is clearer and needs no library.
- **`ValueTask`**: no measured benefit; every send does network I/O.
- **A separate `SendToDevicesAsync`, `SendToTopicAsync`…**: the target is part of the notification, so one
  `SendAsync` covers them all and new target types need no new methods.
- **An `IAsyncEnumerable` streaming batch API**: callers page through large audiences and call `SendBatchAsync` per
  page; a streaming API can be added later without breaking anything.

## 2. The service

```csharp
namespace Hexta.PushCampaigns;

/// <summary>Sends push notifications through the registered provider. Thread-safe; register once (singleton).</summary>
public interface IPushNotificationService
{
    /// <summary>
    /// Sends one notification to its target (one device, many devices, a topic or a condition).
    /// Validation failures and provider errors are returned in the result, not thrown.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="notification"/> is null.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<PushSendResult> SendAsync(PushNotification notification, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends several different notifications with bounded concurrency. Results are in the same order as the input.
    /// One failing notification never stops the others.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="notifications"/> or one of its items is null.</exception>
    /// <exception cref="ArgumentException">More than <see cref="PushCampaignsOptions.MaxNotificationsPerBatch"/> items.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<PushBatchResult> SendBatchAsync(
        IReadOnlyList<PushNotification> notifications,
        CancellationToken cancellationToken = default);
}
```

Why `IReadOnlyList` for the batch: the library needs the count up front (to check the cap and size the result) and
index access to keep results in order. A caller with an `IEnumerable` calls `.ToList()`, which makes the cost visible.

Why a too-large batch is an exception, not a result: the cap is a configured limit the caller controls, so exceeding
it is a programming error. A too-large device list inside a notification, by contrast, is reported as an
`InvalidRequest` result because it usually comes from data (an audience query).

## 3. Notification model

```csharp
namespace Hexta.PushCampaigns;

/// <summary>
/// An immutable push notification. Create one with a factory (ToDevice, ToDevices, ToTopic, ToCondition)
/// and add optional parts with a <c>with</c> expression.
/// </summary>
public sealed record PushNotification
{
    /// <summary>The data key that carries Link to mobile apps: "link". Reserved when Link is set.</summary>
    public const string LinkDataKey = "link";

    /// <summary>Creates a notification for the given target.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    public PushNotification(PushTarget target);

    public static PushNotification ToDevice(string token, string? title = null, string? body = null);
    public static PushNotification ToDevices(IEnumerable<string> tokens, string? title = null, string? body = null);
    public static PushNotification ToTopic(string topic, string? title = null, string? body = null);
    public static PushNotification ToCondition(string condition, string? title = null, string? body = null);

    /// <summary>Who receives it. Exactly one target, by construction.</summary>
    public PushTarget Target { get; init; }

    /// <summary>Title shown to the user. Null with a null Body and no ImageUrl makes a data-only (silent) message.</summary>
    public string? Title { get; init; }

    /// <summary>Text shown to the user.</summary>
    public string? Body { get; init; }

    /// <summary>Picture shown in the expanded notification. Absolute https URI.</summary>
    public Uri? ImageUrl { get; init; }

    /// <summary>Custom key/value data delivered to the app. Never null; empty by default.</summary>
    public IReadOnlyDictionary<string, string> Data { get; init; }

    /// <summary>Where a tap should take the user. Absolute URI (https, or an app scheme such as myapp://orders/1042).</summary>
    public Uri? Link { get; init; }

    /// <summary>Delivery priority. Null lets the provider choose its default.</summary>
    public PushPriority? Priority { get; init; }

    /// <summary>How long the provider keeps the message for an offline device. Null = provider default (FCM: 4 weeks).</summary>
    public TimeSpan? TimeToLive { get; init; }

    /// <summary>Sound to play: "default" or the name of a sound bundled with the app. Null = silent unless the platform defaults apply.</summary>
    public string? Sound { get; init; }

    /// <summary>A newer message with the same key replaces an older undelivered one (and limits duplicates after a retry).</summary>
    public string? CollapseKey { get; init; }

    public AndroidPushOptions? Android { get; init; }
    public ApplePushOptions? Apple { get; init; }
    public WebPushOptions? Web { get; init; }
}

/// <summary>Delivery priority, mapped by each provider to its own values.</summary>
public enum PushPriority
{
    /// <summary>Normal priority: may be delayed to save battery.</summary>
    Normal = 0,
    /// <summary>High priority: delivered immediately and may wake the device. Use for time-sensitive messages only.</summary>
    High = 1,
}
```

Notes on the model:

- **Record, not class with setters.** Immutable after creation, so a notification can be shared across threads and
  reused in a batch. `with` gives a readable way to add optional parts without a builder type. Record equality is
  by value for scalars and by reference for `Data` and the device list; the library never relies on equality.
- **Factories** cover the common cases in one line; the constructor exists for new target types.
- **Data is strings only.** FCM, APNs and Web Push all deliver string maps. The library never serialises objects:
  callers convert values themselves (`amount.ToString(CultureInfo.InvariantCulture)`, or `JsonSerializer.Serialize`
  for a nested object, by their own choice). A null value or an empty key is an `InvalidRequest` result. Reserved
  keys are checked by the provider's validator.
- The library does not copy `Data` or the token list. Don't change them while a send is running.
- **Data-only (silent) messages**: no Title, Body or ImageUrl, at least one data entry. The Firebase provider then sends
  no `notification` block; for Apple it sets `content-available` only if `ApplePushOptions.ContentAvailable` is true
  (Apple throttles background pushes; the caller decides).
- **Link** (decision 4): FCM maps it to `webpush.fcm_options.link` and copies it into the data payload under the
  key `link` for the mobile app's tap handler. When `Link` is set, `link` is reserved: `Data["link"]` is then rejected.
- `ToString()` is overridden to print the target kind and recipient count only, never tokens, text or data, so an
  accidental `logger.LogInformation("{Notification}", n)` leaks nothing.

### Targets

```csharp
namespace Hexta.PushCampaigns;

/// <summary>
/// Who receives a notification. The set of target types is closed (no public constructor), so providers can
/// handle every case; new types may be added in minor versions and providers report them as NotSupported.
/// </summary>
public abstract record PushTarget
{
    private protected PushTarget();

    public static DeviceTarget Device(string token);
    public static DeviceTarget Device(string token, string? provider);                 // ADR 0015
    public static DeviceListTarget Devices(IEnumerable<string> tokens);
    public static DeviceListTarget RoutedDevices(IEnumerable<DeviceToken> devices);    // ADR 0015
    public static TopicTarget Topic(string name);
    public static ConditionTarget Condition(string expression);
}

/// <summary>One device, by its provider registration token.</summary>
public sealed record DeviceTarget : PushTarget
{
    public DeviceTarget(string token);
    public DeviceTarget(string token, string? provider);
    public string Token { get; }
    public string? Provider { get; }    // provider name, matched ignoring case; null = the default provider
    public override string ToString(); // "Device" — never the token
}

/// <summary>Many devices. Duplicates are sent once; the result has one delivery per distinct token.</summary>
public sealed record DeviceListTarget : PushTarget
{
    public IReadOnlyList<string> Tokens { get; }
    public IReadOnlyList<string?>? Providers { get; } // from RoutedDevices: one name per token (null = default); else null
    public override string ToString(); // "Devices (count: 1200)"
}

/// <summary>A device token and the provider that issued it ("Firebase" for phones, "WebPush" for browsers).</summary>
public sealed record DeviceToken
{
    public DeviceToken(string token, string? provider);
    public string Token { get; }
    public string? Provider { get; }    // null = the default provider
    public override string ToString(); // "DeviceToken (WebPush)" — never the token
}

/// <summary>Every device subscribed to a topic (where the provider supports topics).</summary>
public sealed record TopicTarget : PushTarget
{
    public string Name { get; }
    public override string ToString(); // "Topic" — topic names can identify people
}

/// <summary>Devices matching a topic expression, e.g. "'offers' in topics &amp;&amp; 'tamil' in topics" (where supported).</summary>
public sealed record ConditionTarget : PushTarget
{
    public string Expression { get; }
    public override string ToString(); // "Condition"
}
```

Why a closed record hierarchy (alternatives in [ADR 0005](adr/0005-target-modelling.md)): a class with nullable
`Token`, `Tokens`, `Topic` fields allows "none" and "two at once"; a closed hierarchy makes both unrepresentable, works
with `switch` pattern matching in providers, and adding `InstallationTarget` later is not a breaking change for
callers. Constructors throw `ArgumentNullException` for null; empty or malformed values are left to validation, so
they come back as results (they usually come from stored data).

#### Several providers: routing each recipient ([ADR 0015](adr/0015-several-providers-and-routing.md))

When more than one provider is registered (Firebase for phones and Web Push for browsers), each device names the
provider that issued its token; devices that name none, plain token lists, topics and conditions go to
`PushCampaignsOptions.DefaultProvider`. With a single provider none of this is needed and nothing changes.

```csharp
// Stored rows: (Token, Platform) with Platform "android", "ios" or "web"; DefaultProvider = "Firebase".
var devices = rows.Select(x => new DeviceToken(x.Token, x.Platform == "web" ? "WebPush" : null));
var result = await push.SendAsync(
    new PushNotification(PushTarget.RoutedDevices(devices)) { Title = "Diwali offer", Body = "20% off today" },
    cancellationToken);

// result.Provider == "Firebase, WebPush"; result.Deliveries are in the order of rows (one per distinct token per provider).
```

- When every recipient resolves to the same provider, the send is exactly a single-provider send.
- Otherwise the shared rules (core checks, application validators) run on the whole notification; a failure rejects
  it as usual. Each provider's own capabilities and validators run on its share; a failure there fails only that
  provider's recipients, and the others are still sent. Each share is chunked by its provider's own maximum.
- A device naming a provider that is not registered gets a failed delivery, category `NotSupported`, not retryable,
  `ShouldRemoveToken` false; the message lists the registered providers and never repeats the token.
- `RoutedDevices` and `Device(token, provider)` are new names rather than overloads of `Devices` / `ToDevices`, so
  existing calls (including `ToDevices(null!)`) stay unambiguous.

### Platform options

```csharp
namespace Hexta.PushCampaigns;

/// <summary>Android-only settings.</summary>
public sealed record AndroidPushOptions
{
    /// <summary>Notification channel id (Android 8+). The app must create the channel.</summary>
    public string? ChannelId { get; init; }
    /// <summary>A notification with the same tag replaces the previous one in the tray.</summary>
    public string? Tag { get; init; }
    /// <summary>Icon colour, #rrggbb.</summary>
    public string? Color { get; init; }
    /// <summary>Drawable resource name of the small icon.</summary>
    public string? Icon { get; init; }
    /// <summary>Intent action started on tap.</summary>
    public string? ClickAction { get; init; }
}

/// <summary>Apple (APNs) settings.</summary>
public sealed record ApplePushOptions
{
    /// <summary>App icon badge number; 0 clears it.</summary>
    public int? Badge { get; init; }
    /// <summary>Notification category (actions defined by the app).</summary>
    public string? Category { get; init; }
    /// <summary>Groups notifications in Notification Centre.</summary>
    public string? ThreadId { get; init; }
    /// <summary>Wake the app in the background (content-available). Apple throttles these.</summary>
    public bool ContentAvailable { get; init; }
    /// <summary>Let a Notification Service Extension change the content. Set automatically when ImageUrl is set.</summary>
    public bool MutableContent { get; init; }
}

/// <summary>Browser (Web Push) settings.</summary>
public sealed record WebPushOptions
{
    /// <summary>Icon shown with the notification. Absolute https URI.</summary>
    public Uri? Icon { get; init; }
    /// <summary>Small monochrome badge image. Absolute https URI.</summary>
    public Uri? Badge { get; init; }
    /// <summary>Keep the notification on screen until the user acts.</summary>
    public bool RequireInteraction { get; init; }
}
```

Only settings that the major platforms document and that a typical app uses are included. Anything else is a
non-breaking addition later (records with `init` properties can gain properties in minor versions).

## 4. Results and errors

```csharp
namespace Hexta.PushCampaigns;

/// <summary>Result of sending one notification.</summary>
public sealed class PushSendResult
{
    /// <summary>A result built from per-recipient outcomes (counts are computed). For providers and tests.</summary>
    public static PushSendResult Create(string provider, IReadOnlyList<PushDelivery> deliveries);

    /// <summary>A result for a notification rejected before sending (validation, not supported).</summary>
    public static PushSendResult Rejected(string provider, PushError error);

    /// <summary>Name of the provider that handled the send, e.g. "Firebase".</summary>
    public string Provider { get; }

    /// <summary>
    /// One entry per recipient, in input order (after removing duplicate tokens). Empty when the notification
    /// was rejected before sending (see <see cref="Error"/>).
    /// </summary>
    public IReadOnlyList<PushDelivery> Deliveries { get; }

    public int SucceededCount { get; }
    public int FailedCount { get; }

    /// <summary>True when the notification was sent and every recipient succeeded.</summary>
    public bool Succeeded { get; }

    /// <summary>True when some recipients succeeded and some failed.</summary>
    public bool IsPartialFailure { get; }

    /// <summary>
    /// The notification-level error (validation, not supported) when nothing was sent; otherwise the first
    /// recipient error, if any. Convenient for single-device sends; for lists, read <see cref="Deliveries"/>.
    /// </summary>
    public PushError? Error { get; }
}

/// <summary>Result of <see cref="IPushNotificationService.SendBatchAsync"/>.</summary>
public sealed class PushBatchResult
{
    /// <summary>A batch result built from per-notification results (counts are computed). For tests.</summary>
    public static PushBatchResult Create(IReadOnlyList<PushSendResult> results);

    /// <summary>One result per notification, in input order.</summary>
    public IReadOnlyList<PushSendResult> Results { get; }

    /// <summary>Notifications that were sent and succeeded for every recipient.</summary>
    public int SucceededCount { get; }

    /// <summary>Notifications that were rejected or failed for at least one recipient.</summary>
    public int FailedCount { get; }

    /// <summary>True when every notification succeeded for every recipient.</summary>
    public bool Succeeded { get; }
}

/// <summary>Outcome for one recipient.</summary>
public sealed class PushDelivery
{
    /// <summary>For providers: a successful delivery.</summary>
    public static PushDelivery Success(string recipient, string? messageId);

    /// <summary>For providers: a failed delivery.</summary>
    public static PushDelivery Failure(string recipient, PushError error);

    /// <summary>
    /// The device token, topic name or condition this outcome is for, so the caller can update its records.
    /// Not included in <see cref="ToString"/>.
    /// </summary>
    public string Recipient { get; }

    public bool Succeeded { get; }

    /// <summary>The provider's message id on success (FCM: "projects/…/messages/…").</summary>
    public string? MessageId { get; }

    public PushError? Error { get; }

    /// <summary>True only when the token is no longer registered (TokenNotRegistered): the caller should delete it.</summary>
    public bool ShouldRemoveToken { get; }

    public override string ToString(); // "Failed: TokenNotRegistered" — never the recipient
}

/// <summary>What went wrong, in provider-neutral terms. Messages are safe to show and log.</summary>
public sealed class PushError
{
    /// <summary>Creates an error. <see cref="IsRetryable"/> defaults from the category.</summary>
    public PushError(PushErrorCategory category, string message);

    public PushErrorCategory Category { get; }

    /// <summary>A short, safe description chosen by the library or provider. Never contains tokens, secrets or content.</summary>
    public string Message { get; }

    /// <summary>The provider's own error code, e.g. "Unregistered", for diagnostics.</summary>
    public string? ProviderCode { get; init; }

    /// <summary>Whether sending the same message again later may succeed.</summary>
    public bool IsRetryable { get; init; }

    /// <summary>How long the provider asked to wait before retrying, if it said.</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>
    /// True when the provider or its SDK already retried this failure. The library then does not retry it again,
    /// so requests are not multiplied.
    /// </summary>
    public bool ProviderRetried { get; init; }
}

/// <summary>Kinds of failure. See docs/architecture.md section 6 for defaults and provider mappings.</summary>
public enum PushErrorCategory
{
    Unknown = 0,
    InvalidRequest,
    NotSupported,
    AuthenticationFailed,
    AuthorizationFailed,
    InvalidToken,
    TokenNotRegistered,
    RateLimited,
    ProviderUnavailable,
    NetworkFailure,
    Timeout,
    ProviderRejected,
}
```

Why classes, not records, for results: results are produced by the library and read by callers; record `with` and
value equality add nothing, and a record's generated `ToString()` would print the recipient token.

`PushErrorCategory` has no `Cancelled` (cancellation is an exception) and no `PartialFailure` (that is a result shape:
`IsPartialFailure`). New categories may be added in minor versions; callers should handle unknown values as `Unknown`.

## 5. Provider contract

```csharp
namespace Hexta.PushCampaigns;

/// <summary>
/// Implemented by provider packages. Registered as a singleton; must be thread-safe.
/// The service validates, de-duplicates, chunks and retries; a provider only maps and sends.
/// </summary>
public interface IPushNotificationProvider
{
    /// <summary>Short provider name for results, logs and metrics, e.g. "Firebase".</summary>
    string Name { get; }

    /// <summary>Which target types this provider can send to.</summary>
    PushProviderCapabilities Capabilities { get; }

    /// <summary>Most device tokens accepted in one <see cref="SendAsync"/> call (FCM: 500).</summary>
    int MaxDevicesPerRequest { get; }

    /// <summary>
    /// Sends a notification that has already been validated. The target is a <see cref="DeviceTarget"/>,
    /// a <see cref="DeviceListTarget"/> with at most <see cref="MaxDevicesPerRequest"/> distinct tokens,
    /// a <see cref="TopicTarget"/> or a <see cref="ConditionTarget"/>, as allowed by <see cref="Capabilities"/>.
    /// Returns exactly one delivery per recipient, in order. Provider errors are returned, not thrown;
    /// cancellation throws <see cref="OperationCanceledException"/>.
    /// </summary>
    Task<IReadOnlyList<PushDelivery>> SendAsync(PushNotification notification, CancellationToken cancellationToken);
}

[Flags]
public enum PushProviderCapabilities
{
    None = 0,
    Devices = 1,
    DeviceLists = 2,
    Topics = 4,
    Conditions = 8,
}

/// <summary>
/// An extra validation rule, run before every send. Providers register their limits this way (scoped to themselves
/// with AddProviderValidator); applications add their own with AddValidator. Registered as a singleton; must be
/// thread-safe and fast (no I/O).
/// </summary>
public interface IPushNotificationValidator
{
    /// <summary>Returns null when the notification is valid, or an error (category InvalidRequest) when not.</summary>
    PushError? Validate(PushNotification notification);
}
```

Why one `SendAsync` and no batch method in the provider: see architecture.md section 3 (FCM's batch is one HTTP
request per message anyway). If a future provider has a real multi-message request, a batch method can be added as a
default interface method without breaking existing providers.

Why `Task<IReadOnlyList<PushDelivery>>` and not `PushSendResult`: the service builds the result (counts, provider
name, merging retried attempts); the provider only reports per-recipient outcomes.

`Name` is also the routing key when several providers are registered (ADR 0015): it must be non-empty and different
from every other provider's name, ignoring case, and it should stay stable because products store it with tokens
("Firebase", "WebPush"). A provider still receives only its own tokens, as a plain `DeviceTarget` or
`DeviceListTarget`. Because routing creates providers during start-up validation, a provider must not read
`IOptions<PushCampaignsOptions>.Value` in its constructor.

## 6. Dependency injection and options

```csharp
namespace Microsoft.Extensions.DependencyInjection;

public static class PushCampaignsServiceCollectionExtensions
{
    /// <summary>Registers the push service with default options. Safe to call more than once.</summary>
    public static PushCampaignsBuilder AddPushCampaigns(this IServiceCollection services);

    /// <summary>Registers the push service and configures options in code.</summary>
    public static PushCampaignsBuilder AddPushCampaigns(
        this IServiceCollection services, Action<PushCampaignsOptions> configure);

    /// <summary>Registers the push service and binds options from a configuration section (e.g. "PushCampaigns").</summary>
    public static PushCampaignsBuilder AddPushCampaigns(
        this IServiceCollection services, IConfiguration configuration);
}
```

```csharp
namespace Hexta.PushCampaigns;

/// <summary>Configures push campaigns after <c>AddPushCampaigns()</c>. Provider packages add extension methods to it.</summary>
public sealed class PushCampaignsBuilder
{
    public IServiceCollection Services { get; }

    /// <summary>
    /// Registers the provider (singleton). For provider packages. Registering the same provider again does nothing.
    /// Several different providers need PushCampaignsOptions.DefaultProvider; without it start-up fails
    /// (options validation, OptionsValidationException). ADR 0015.
    /// </summary>
    public PushCampaignsBuilder AddProvider<TProvider>() where TProvider : class, IPushNotificationProvider;

    /// <summary>Adds a validation rule run for every send (singleton). Adding the same type twice registers it once.</summary>
    public PushCampaignsBuilder AddValidator<TValidator>() where TValidator : class, IPushNotificationValidator;

    /// <summary>
    /// Adds a validation rule run only for recipients sent through TProvider (singleton). For provider packages, so
    /// one provider's limits don't reject another provider's recipients. With one provider it acts like AddValidator.
    /// </summary>
    public PushCampaignsBuilder AddProviderValidator<TProvider, TValidator>()
        where TProvider : class, IPushNotificationProvider
        where TValidator : class, IPushNotificationValidator;
}

/// <summary>Core options. Validated at start-up.</summary>
public sealed class PushCampaignsOptions
{
    /// <summary>Default configuration section name: "PushCampaigns".</summary>
    public const string SectionName = "PushCampaigns";

    /// <summary>Provider calls running at once per SendAsync/SendBatchAsync call. 1–64, default 2.</summary>
    public int MaxConcurrency { get; set; } = 2;

    /// <summary>Tokens per provider call; capped at the provider's maximum. 1–10,000, default 250.</summary>
    public int ChunkSize { get; set; } = 250;

    /// <summary>Most tokens in one DeviceListTarget. 1–1,000,000, default 10,000.</summary>
    public int MaxDevicesPerSend { get; set; } = 10_000;

    /// <summary>Most notifications in one SendBatchAsync call. 1–100,000, default 1,000.</summary>
    public int MaxNotificationsPerBatch { get; set; } = 1_000;

    /// <summary>Time limit for one provider call. 100 ms–10 min, default 120 s.</summary>
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(120);

    public PushRetryOptions Retry { get; set; } = new();

    /// <summary>
    /// The provider (by name, ignoring case) for topics, conditions and devices that name no provider. Required with
    /// several providers; optional with one, where it must name that provider. Default null. ADR 0015.
    /// </summary>
    public string? DefaultProvider { get; set; }
}

/// <summary>Retry options for transient failures. See docs/adr/0004-resilience.md.</summary>
public sealed class PushRetryOptions
{
    /// <summary>Retries after the first attempt. 0 turns retry off. 0–10, default 2.</summary>
    public int MaxRetries { get; set; } = 2;

    /// <summary>First backoff step; doubles each retry, with jitter. Default 1 s.</summary>
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Longest wait before a retry. A provider Retry-After longer than this is not waited for in-process. Default 30 s.</summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Retry timed-out attempts. Off by default: the message may already have been delivered.</summary>
    public bool RetryOnTimeout { get; set; }
}
```

What `AddPushCampaigns` registers (all `TryAdd*`): `IPushNotificationService` (singleton), the built-in validator,
`TimeProvider.System` (if none), options with `ValidateOnStart()`, and a start-up check of the providers: at least
one; with several, `DefaultProvider` set; and, when routing is in use (several providers or `DefaultProvider` set),
non-empty distinct names and a `DefaultProvider` that matches one of them (ADR 0015).

Options validation uses a hand-written `IValidateOptions<T>` (no DataAnnotations: it needs reflection and trimming
annotations, and the rules include cross-field checks).

### Firebase package

```csharp
namespace Hexta.PushCampaigns.Firebase;

/// <summary>Firebase Cloud Messaging settings. Exactly one credential source must be set.</summary>
public sealed class FirebasePushOptions
{
    /// <summary>Default configuration section name: "PushCampaigns:Firebase".</summary>
    public const string SectionName = "PushCampaigns:Firebase";

    /// <summary>Firebase / Google Cloud project id. Optional when the credential contains it.</summary>
    public string? ProjectId { get; set; }

    /// <summary>
    /// Service-account key JSON, or base64 of it (handy in environment variables). A secret: supply it from a
    /// secret store or environment variable, never from a committed file.
    /// </summary>
    public string? CredentialJson { get; set; }

    /// <summary>Path to a service-account key file.</summary>
    public string? CredentialFile { get; set; }

    /// <summary>Use Application Default Credentials (GOOGLE_APPLICATION_CREDENTIALS, workload identity, gcloud).</summary>
    public bool UseApplicationDefaultCredentials { get; set; }

    /// <summary>A credential created in code (for example from a secret manager client). Not bindable from configuration.</summary>
    public GoogleCredential? Credential { get; set; }

    /// <summary>Validate messages with FCM without delivering them. For tests and staging.</summary>
    public bool DryRun { get; set; }

    /// <summary>Checks the key with a validate-only message at start-up, and stops the application when it fails (0.10.1, ADR 0020).</summary>
    public bool CheckOnStart { get; set; }
}
```

```csharp
namespace Microsoft.Extensions.DependencyInjection;

public static class FirebasePushCampaignsBuilderExtensions
{
    /// <summary>Uses Firebase Cloud Messaging, with options bound from a configuration section.</summary>
    public static PushCampaignsBuilder AddFirebase(this PushCampaignsBuilder builder, IConfiguration configuration);

    /// <summary>Uses Firebase Cloud Messaging, with options set in code.</summary>
    public static PushCampaignsBuilder AddFirebase(this PushCampaignsBuilder builder, Action<FirebasePushOptions> configure);

    /// <summary>
    /// Uses Firebase Cloud Messaging through a FirebaseApp the application already created (for example, one it
    /// also uses for Firebase Auth). The library never deletes this app.
    /// </summary>
    public static PushCampaignsBuilder AddFirebase(
        this PushCampaignsBuilder builder, FirebaseApp app, Action<FirebasePushOptions>? configure = null);
}
```

`AddFirebase` registers the provider (`AddProvider<FirebasePushProvider>()`), the FCM validator for Firebase
recipients only (`AddProviderValidator<FirebasePushProvider, FirebaseLimitsValidator>()`, ADR 0015), the internal client holder, and `FirebasePushOptions` with
`ValidateOnStart()`. Options validation checks exactly one credential source (none needed when an app is passed in),
that `CredentialFile` exists, and that `CredentialJson` parses as a service-account key — without putting any of
it in the error message.

### Web Push package

Browser push with the Web Push protocol (RFC 8030), message encryption (RFC 8291) and VAPID (RFC 8292), built on the
base class library with no third-party package. Decisions in [ADR 0012](adr/0012-web-push-provider.md).

```csharp
namespace Hexta.PushCampaigns.WebPush;

/// <summary>VAPID identity and delivery defaults. Subject and both keys are required and checked at start-up.</summary>
public sealed class WebPushProviderOptions
{
    /// <summary>"PushCampaigns:WebPush".</summary>
    public const string SectionName = "PushCampaigns:WebPush";

    /// <summary>The IHttpClientFactory client name, "Hexta.PushCampaigns.WebPush", for adding handlers or a proxy.</summary>
    public const string HttpClientName = "Hexta.PushCampaigns.WebPush";

    /// <summary>28 days: the longest DefaultTimeToLive.</summary>
    public static readonly TimeSpan MaxTimeToLive;

    /// <summary>fcm.googleapis.com, push.services.mozilla.com, notify.windows.com, push.apple.com.</summary>
    public static IReadOnlyList<string> KnownPushServiceHosts { get; }

    /// <summary>"mailto:…" or "https://…": how push services contact the sender. Required.</summary>
    public string? Subject { get; set; }

    /// <summary>VAPID public key, 65-byte uncompressed P-256 point, URL-safe base64. Browsers subscribe with it.</summary>
    public string? PublicKey { get; set; }

    /// <summary>VAPID private key, 32 bytes, URL-safe base64. A secret: from a secret store, never a committed file.</summary>
    public string? PrivateKey { get; set; }

    /// <summary>TTL when the notification sets none. 0–28 days, default 28 days.</summary>
    public TimeSpan DefaultTimeToLive { get; set; }

    /// <summary>Urgency when the notification sets no Priority. Null = no header (normal).</summary>
    public WebPushUrgency? DefaultUrgency { get; set; }

    /// <summary>Topic header when CollapseKey is not a valid topic. 1–32 of [A-Za-z0-9-_]. Null = none.</summary>
    public string? DefaultTopic { get; set; }

    /// <summary>Push-service hosts allowed as endpoints. Empty = KnownPushServiceHosts.</summary>
    public IList<string> AllowedEndpointHosts { get; }

    /// <summary>HTTP requests at once within one provider call. 1–64, default 10.</summary>
    public int MaxConcurrentRequests { get; set; } = 10;
}

/// <summary>RFC 8030 urgency.</summary>
public enum WebPushUrgency { VeryLow = 0, Low = 1, Normal = 2, High = 3 }

/// <summary>A browser subscription. Its token is the browser's JSON; ToString() prints nothing secret.</summary>
public sealed record WebPushSubscription
{
    public WebPushSubscription(Uri endpoint, string p256dh, string auth);

    public Uri Endpoint { get; }
    public string P256dh { get; }
    public string Auth { get; }

    /// <summary>{"endpoint":"…","keys":{"p256dh":"…","auth":"…"}} — what JSON.stringify(subscription) gives.</summary>
    public string ToToken();

    /// <summary>Reads a token: https endpoint, 65-byte p256dh, 16-byte auth. Other members are ignored.</summary>
    public static bool TryParse(string? token, out WebPushSubscription? subscription);

    /// <exception cref="FormatException">Not a valid subscription (the message never contains the token).</exception>
    public static WebPushSubscription Parse(string token);
}

/// <summary>A VAPID key pair in URL-safe base64. ToString() prints the public key only.</summary>
public sealed class VapidKeyPair
{
    public string PublicKey { get; }
    public string PrivateKey { get; }
    public static VapidKeyPair Generate();
}
```

```csharp
namespace Microsoft.Extensions.DependencyInjection;

public static class WebPushCampaignsBuilderExtensions
{
    /// <summary>Uses Web Push, with options bound from a configuration section.</summary>
    public static PushCampaignsBuilder AddWebPush(this PushCampaignsBuilder builder, IConfiguration configuration);

    /// <summary>Uses Web Push, with options set in code.</summary>
    public static PushCampaignsBuilder AddWebPush(this PushCampaignsBuilder builder, Action<WebPushProviderOptions> configure);
}
```

`AddWebPush` registers the provider (`AddProvider<WebPushProvider>()`, name `"WebPush"`, capabilities `Devices` and
`DeviceLists`, 100 subscriptions per call), the limits validator, the VAPID signer (singleton, owns the key), the
named `HttpClient` (with the factory's URL logging removed: endpoints identify browsers) and
`WebPushProviderOptions` with `ValidateOnStart()`. Options validation checks the subject, that both keys have the
right size and belong together, and the ranges above, naming the setting but never its value.

Why the target is a token string and not a new target type: the core's targets and results already carry one string
per device, and `PushDelivery.Recipient` gives it back unchanged, so the caller can delete exactly the subscription
that expired. A new `PushTarget` subtype would change the core's public API for no gain (ADR 0012, decision 2).

Usage:

```csharp
builder.Services.AddPushCampaigns(builder.Configuration.GetSection(PushCampaignsOptions.SectionName))
    .AddWebPush(builder.Configuration.GetSection(WebPushProviderOptions.SectionName));

// The application stored endpoint, p256dh and auth when the browser subscribed.
var token = new WebPushSubscription(new Uri(row.Endpoint), row.P256dh, row.Auth).ToToken();

var result = await push.SendAsync(
    PushNotification.ToDevice(token, title: "Fresh mangoes in today", body: "Alphonso, ₹450 a dozen") with
    {
        Link = new Uri("https://shop.example.com/offers/mangoes"),
        CollapseKey = "offers",
        Web = new WebPushOptions { Icon = new Uri("https://shop.example.com/icon-192.png") },
    },
    cancellationToken);

if (result.Deliveries is [{ ShouldRemoveToken: true }])
{
    await subscriptions.DeleteAsync(row.Id, cancellationToken); // 404 or 410: the browser unsubscribed
}
```

Configuration (`appsettings.json` holds no private key):

```json
{
  "PushCampaigns": {
    "WebPush": {
      "Subject": "mailto:support@example.com",
      "PublicKey": "<the public key from VapidKeyPair.Generate()>",
      "DefaultUrgency": "Normal"
    }
  }
}
```

```bash
PushCampaigns__WebPush__PrivateKey=<the private key, injected by the secret store>
```

Keys: generate one pair per environment (`VapidKeyPair.Generate()`, or `dotnet run -- generate-keys` in the Web Push
sample) and keep it. The private key belongs in a secret store or environment variable, never in a committed
`appsettings` file; the public key is also given to the web app for subscribing. Subscriptions are tied to the public
key, so changing the keys makes every existing subscription stop working and browsers must subscribe again (README,
"Web Push keys").

Decided with ADR 0012 (1 Dec 2026): the push-service allow-list is on by default, the Angular-shaped payload is the only
shape, `MaxConcurrentRequests` stays 10, a 429 without Retry-After waits 60 seconds, and a 403 flags the subscription
for removal except when every recipient of a provider call (2 or more) is refused or the answer names the JWT, which
keeps the subscriptions and reports `AuthenticationFailed`.

## 7. Configuration three ways

`appsettings.json` (no secrets in it):

```json
{
  "PushCampaigns": {
    "MaxConcurrency": 4,
    "Retry": { "MaxRetries": 2 },
    "Firebase": {
      "ProjectId": "my-project-id",
      "UseApplicationDefaultCredentials": true
    }
  }
}
```

Environment variables (the key comes from the deployment's secret store):

```bash
PushCampaigns__Firebase__ProjectId=my-project-id
PushCampaigns__Firebase__CredentialJson=<base64 of the service-account key, injected by the secret store>
```

Phones and browsers from one host (ADR 0015):

```json
{
  "PushCampaigns": {
    "DefaultProvider": "Firebase",
    "Firebase": { "ProjectId": "my-project-id", "UseApplicationDefaultCredentials": true },
    "WebPush": { "Subject": "mailto:support@example.com" }
  }
}
```

```csharp
builder.Services.AddPushCampaigns(configuration.GetSection("PushCampaigns"))
    .AddFirebase(configuration.GetSection("PushCampaigns:Firebase"))
    .AddWebPush(configuration.GetSection("PushCampaigns:WebPush"));   // VAPID keys from the secret store
```

Code:

```csharp
builder.Services.AddPushCampaigns(options => options.MaxConcurrency = 2)
    .AddFirebase(options =>
    {
        options.ProjectId = "my-project-id";
        options.Credential = credentialFromMySecretManager; // a GoogleCredential
    });
```

## 8. Usage examples

All examples compile against the API above once it is implemented (phase 2–3); the sample project will contain them.

### Registration (Minimal API)

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddPushCampaigns(builder.Configuration.GetSection(PushCampaignsOptions.SectionName))
    .AddFirebase(builder.Configuration.GetSection(FirebasePushOptions.SectionName));

var app = builder.Build();
```

### Single device

```csharp
app.MapPost("/orders/{orderNumber}/ready", async (
    string orderNumber, DeviceTokenStore tokens, IPushNotificationService push, CancellationToken cancellationToken) =>
{
    var token = await tokens.GetForCustomerAsync(orderNumber, cancellationToken);

    var result = await push.SendAsync(
        PushNotification.ToDevice(token, title: "Order ready", body: $"Your order #{orderNumber} is packed"),
        cancellationToken);

    if (result.Deliveries is [{ ShouldRemoveToken: true }])
    {
        await tokens.DeleteAsync(token, cancellationToken);
    }

    return result.Succeeded ? Results.Ok() : Results.Problem(result.Error!.Message);
});
```

### Many devices

```csharp
IReadOnlyList<string> tokens = await deviceStore.GetActiveTokensAsync(cancellationToken); // e.g. 1,200 tokens

var result = await push.SendAsync(
    PushNotification.ToDevices(tokens, title: "Weekend offer", body: "20% off all items until Sunday"),
    cancellationToken);
// The library sends 5 chunks (250, 250, 250, 250, 200), at most MaxConcurrency at a time.

logger.LogInformation("Offer sent: {Succeeded} delivered, {Failed} failed", result.SucceededCount, result.FailedCount);

var deadTokens = result.Deliveries.Where(d => d.ShouldRemoveToken).Select(d => d.Recipient).ToList();
await deviceStore.DeleteAsync(deadTokens, cancellationToken);
```

### Topic

```csharp
var result = await push.SendAsync(
    PushNotification.ToTopic("offers", title: "New arrivals", body: "See what came in this week")
        with { ImageUrl = new Uri("https://cdn.example.com/arrivals.jpg") },
    cancellationToken);
```

### Batch (different messages)

```csharp
var notifications = customers
    .Select(customer => PushNotification.ToDevice(customer.DeviceToken,
        title: "Payment received",
        body: $"We received {customer.LastPayment.ToString("C", customer.Culture)}. Thank you!"))
    .ToList();

PushBatchResult batch = await push.SendBatchAsync(notifications, cancellationToken);

for (var index = 0; index < batch.Results.Count; index++)
{
    if (!batch.Results[index].Succeeded)
    {
        await outbox.MarkFailedAsync(customers[index].Id, batch.Results[index].Error!, cancellationToken);
    }
}
```

### Data-only (silent)

```csharp
var result = await push.SendAsync(
    PushNotification.ToDevice(token) with
    {
        Data = new Dictionary<string, string> { ["type"] = "sync", ["since"] = "2026-11-24T10:00:00Z" },
        Apple = new ApplePushOptions { ContentAvailable = true },
    },
    cancellationToken);
```

### Notification plus data, with platform options

```csharp
var notification = PushNotification.ToDevice(token, title: "Invoice paid", body: "Invoice INV-1042 was paid") with
{
    Data = new Dictionary<string, string> { ["invoiceId"] = "1042" },
    Link = new Uri("myapp://invoices/1042"),
    Priority = PushPriority.High,
    CollapseKey = "invoice-1042",
    Android = new AndroidPushOptions { ChannelId = "payments" },
    Apple = new ApplePushOptions { Badge = 1 },
};

var result = await push.SendAsync(notification, cancellationToken);
```

### Error handling

```csharp
try
{
    var result = await push.SendAsync(notification, cancellationToken);

    foreach (var delivery in result.Deliveries.Where(d => !d.Succeeded))
    {
        switch (delivery.Error!.Category)
        {
            case PushErrorCategory.TokenNotRegistered:
                await deviceStore.DeleteAsync(delivery.Recipient, cancellationToken);
                break;

            case PushErrorCategory.RateLimited or PushErrorCategory.ProviderUnavailable when delivery.Error.IsRetryable:
                // The library already retried what it safely could. Try again later.
                await scheduler.RetryLaterAsync(notification, delivery.Error.RetryAfter ?? TimeSpan.FromMinutes(5), cancellationToken);
                break;

            case PushErrorCategory.AuthenticationFailed or PushErrorCategory.AuthorizationFailed:
                logger.LogError("Push credentials are wrong: {Message}", delivery.Error.Message);
                break;
        }
    }

    if (result.Error is { Category: PushErrorCategory.InvalidRequest } invalid)
    {
        return Results.BadRequest(invalid.Message); // e.g. "The message is larger than the provider allows (4,096 bytes)."
    }
}
catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
{
    // The caller went away; nothing to do.
}
```

### Unit testing an application that sends pushes

```csharp
var push = Substitute.For<IPushNotificationService>();
push.SendAsync(Arg.Any<PushNotification>(), Arg.Any<CancellationToken>())
    .Returns(PushSendResult.Create("Fake", [PushDelivery.Success("token-1", messageId: "message-1")]));
```

`PushSendResult.Create` and `PushSendResult.Rejected` exist for exactly this (and for the library's own tests); they
compute the counts from the deliveries, so a hand-built result can't be inconsistent.

## 9. Differences from the phase 1 proposal (phase 2, 24 Nov 2026)

All 23 core types shipped as proposed, with these changes:

- **`PushBatchResult` counts notifications, not recipients.** `SucceededCount` / `FailedCount` count notifications
  that fully succeeded / did not. A rejected notification has no recipients, so recipient totals could show
  "0 failed" for a failed batch. Per-recipient counts stay on each `PushSendResult`.
- **`PushBatchResult.Create`** added (decision 8), next to `PushSendResult.Create` / `Rejected` and
  `PushDelivery.Success` / `Failure`.
- **`PushNotification.LinkDataKey`** (`"link"`) added as a public constant, because the key is fixed (decision 4)
  and apps need to read it.
- **`ToString()` overrides** on targets, notifications, deliveries and results print kinds and counts only, never
  tokens, topics, conditions or content. `PushError.ToString()` prints category, provider code and message.
- **`PushError` constructor** rejects an empty or white-space message (`ArgumentException`).
- **Link rules:** absolute https, or an app scheme such as `myapp://`; `http` only for loopback addresses (local
  testing); `javascript`, `data`, `file` and `vbscript` are refused.
- **Token rules:** a token that is empty, longer than 4,096 characters, or contains spaces or control characters
  fails as `InvalidToken` for that recipient only.
- **Topic names** with spaces or control characters are rejected by the core; the exact pattern is the provider's
  rule (FCM's in phase 3).
- **`AttemptTimeout`** accepts 100 ms to 10 minutes (proposal said 1 s), so short timeouts can be tested.
- **A provider with only `DeviceLists`** gets a single device as a list of one; a provider with only `Devices` gets
  a list as one call per device. Both are covered by tests.
- **Provider count check** is part of the options validator: no provider, or two different providers, fail at
  start-up (`ValidateOnStart`) and also on first use when there is no host. Registering the same provider twice is
  harmless. *Since ADR 0015 (1 Dec 2026), two different providers are allowed when `DefaultProvider` is set.*
- **Metrics** are recorded only when the container has an `IMeterFactory` (for example after `services.AddMetrics()`
  or in any ASP.NET Core / generic host app); tracing works whenever a listener is attached.

## 10. Campaigns package (phase 5, 1 Dec 2026)

Package `Hexta.PushCampaigns.Campaigns`, namespace `Hexta.PushCampaigns.Campaigns`. Spec:
[campaigns-design.md](campaigns-design.md), decision record [ADR 0011](adr/0011-campaign-engine-in-the-package.md).
Depends on the core package only (no provider, no EF Core, no ASP.NET Core).

### Registration

```csharp
builder.Services.AddPushCampaigns(configuration.GetSection("PushCampaigns"))
    .AddFirebase(configuration.GetSection("PushCampaigns:Firebase"))
    .AddCampaigns(configuration.GetSection("PushCampaigns:Campaigns"))   // or .AddCampaigns(o => ...)
    .AddAudienceSource<MyAudienceSource>()                               // the product's adapter
    .AddInMemoryCampaignStore();                                         // tests and samples; .AddEntityFrameworkStore<TContext>() (§11)
```

`AddCampaigns` binds `CampaignOptions`, validates them at start-up (`ValidateOnStart`) and registers the services
below as scoped (so a database store and adapter can be scoped too), `IFestivalCalendar` as a singleton and
`TimeProvider.System` if none is registered. `AddAudienceSource<T>` registers the adapter (scoped, so it may use a
DbContext). `AddCampaignStore<T>` registers any `IPushCampaignStore` (scoped); `AddInMemoryCampaignStore()` registers
one shared in-memory store.

### Configuration: `CampaignOptions` (section `PushCampaigns:Campaigns`)

| Property | Type | Default | Rule |
|---|---|---|---|
| `TimeZone` | string | `"Asia/Kolkata"` | an IANA or Windows id the machine knows |
| `QuietHours.From` / `.To` | string `HH:mm` | `"21:00"` / `"09:00"` | both empty = no quiet hours; may cross midnight |
| `WeeklyCap` | int | 2 | 1–50: campaign pushes per person per 7 days, all senders |
| `DefaultLanguage` | string | `"en"` | must be one of `Languages` |
| `Languages` | list of `{ Code, Name }` | English only | codes unique |
| `Image.MaxBytes` / `.AspectRatio` | long / string | 1 MiB / `"2:1"` | 1 KiB–5 MiB; `W:H` |
| `Text.TitleMax` / `.BodyMax` | int | 65 / 240 | 10–200 / 20–1,000 |
| `Channel.AndroidChannelId` / `.AndroidChannelName` | string | `"offers"` / `"Offers and tips"` | not empty |
| `Senders.Platform` / `.Tenant` | `SenderOptions` | see below | at least one enabled |
| `Dimensions` | list of `DimensionOptions` | none | keys unique |
| `Links` | list of `{ Key, Label, Path }` | none | keys unique, path starts with `/` |
| `FestivalCalendar.Enabled` / `.Source` | bool / string | true / `"BuiltInIndia"` | known source |
| `Retention.ResultsDays` | int | 365 | 7–3,650 |
| `Storage.Schema` / `.TablePrefix` | string | `"push"` / `"Push"` | identifiers (used by the EF Core store) |
| `SendChunkSize` | int | 1,000 | 1–10,000 devices per send call |

`SenderOptions`: `Enabled` (bool), `Policy` (authorization policy name for the endpoints package), `Devices`
(`PushDeviceKind` list), `WeeklyCapPerTenant` (int?, tenant only), `RequireOptIn` (bool). Defaults: Platform —
enabled, `"PlatformAdmin"`, Android + Ios + Browser, no opt-in needed; Tenant — enabled, `"TenantAdmin"`, Browser,
3 a week per tenant, opt-in required.

`DimensionOptions`: `Key`, `Label`, `Type` (`DimensionType`: `MultiSelect`, `Choice`, `DaysAgo`, `Language`,
`Device`), `Options` (inline values) **or** a named source written as a plain string in configuration
(`"Options": "IndianStates"` or `"FromProduct"`; bound to `OptionsSource`), `Senders` (which sender kinds may use it;
empty = both).

### Product adapter

```csharp
public interface IPushAudienceSource
{
    IAsyncEnumerable<PushRecipient> GetRecipientsAsync(PushSender sender, CancellationToken cancellationToken);
    Task<IReadOnlyList<PushOption>> GetOptionsAsync(string dimensionKey, PushSender sender, CancellationToken cancellationToken);
}
public sealed record PushRecipient(string RecipientId, string? TenantId, string? Language,
    IReadOnlyDictionary<string, string?> Facts);
public sealed record PushOption(string Value, string Label);
```

Changed from campaigns-design.md §3: recipients are an `IAsyncEnumerable`, not an `IQueryable`, because the engine
filters on `Facts` in memory and a store-neutral package can't translate those filters to SQL. The product narrows
the set first (tenant, active, not deleted); the engine applies the campaign's conditions. A tenant sender only ever
gets recipients whose `TenantId` equals its own, whatever the adapter returns.

### Model

- `PushSenderKind` { `Platform`, `Tenant` }; `PushSender(Kind, TenantId, UserId)` with `Platform(userId)` and
  `Tenant(tenantId, userId)` factories. `UserId` is the person using the editor (their devices get test sends).
- `PushDeviceKind` { `Android`, `Ios`, `Browser` }.
- `AudienceScope(Kind, TenantId)`: whose devices and preferences — the product's users (`Platform`, no tenant) or one
  tenant's customers (`Tenant`, tenant id). `AudienceScope.For(sender)`.
- `PushDevice(Scope, RecipientId, Token, Kind, Language, RegisteredAt)`.
- `PushPreference(Scope, RecipientId, OffersEnabled, Language)` — `OffersEnabled` null means "not chosen": allowed for
  senders without `RequireOptIn`, refused for those with it.
- `AudienceCondition(DimensionKey, Values, Comparison, Days)` with `DaysComparison` { `WithinLast`, `NotWithinLast` }
  for `DaysAgo` dimensions (the fact is an ISO 8601 date or date-time; a missing fact never matches `WithinLast` and
  always matches `NotWithinLast`). All conditions must match (AND); values within one condition are OR.
- `CampaignContent(Language, Title, Body, ImageUrl, Link)`.
- `PushCampaign` (sealed record): `Id`, `Sender`, `Name`, `Contents`, `Audience`, `Status` (`CampaignStatus`:
  `Draft`, `Scheduled`, `Sending`, `Sent`, `Cancelled`), `ScheduledFor`, `NotBefore` (set when quiet hours defer it),
  `CreatedAt`, `SentAt`.
- `CampaignRecipientResult(CampaignId, RecipientId, Outcome, SkipReason, Error, At)` with `RecipientOutcome`
  { `Sent`, `Failed`, `Skipped` } and `SkipReason` { `OptedOut`, `NotOptedIn`, `WeeklyCap`, `TenantCap`, `NoDevice` }.
- `CampaignEvent(CampaignId, RecipientId, Kind, Action, At)` with `CampaignEventKind` { `Opened`, `Action` }.
- `CampaignSummary(Sent, Failed, Skipped by reason, Opened, Actions)`; `AudienceEstimate(People, Devices)`.

### Storage

`IPushCampaignStore` — campaigns (save, get, list by sender, due), devices (upsert, remove, get by scope and
recipients), preferences (get, set), send history (sent counts since a time, per recipient and per tenant), results
and events. `InMemoryPushCampaignStore` implements it (thread-safe) for tests and samples.

### Services

- `IPushCampaignService`: `EstimateAsync(sender, audience)`, `CreateDraftAsync(sender, name, contents, audience)`,
  `UpdateDraftAsync(sender, id, …)` (drafts only), `ScheduleAsync(sender, id, sendAt)` (`null` or a past time = now;
  a time in quiet hours sets `NotBefore` to the end of the window), `CancelAsync(sender, id)` (drafts and scheduled
  only), `GetAsync`, `ListAsync`, `TestSendAsync(sender, id)`, `GetSummaryAsync`. Every call takes the sender and
  only sees that sender's campaigns (another tenant gets null or "No such campaign."). Content is checked against the
  configuration (default language present, configured languages once each, lengths, https image, link is a path
  starting with `/` or an https address) and conditions against the dimensions the sender may use; problems come back
  as one `CampaignValidationException` with every message in `Problems`.
- `IPushCampaignDispatcher.DispatchDueAsync()`: sends every campaign whose time has come, unless it is now quiet hours
  in the configured time zone (then `NotBefore` moves to the end of the window: deferred, never dropped), and returns
  a `DispatchReport`. `TryChangeStatusAsync(id, currentStatus, newStatus)` on the store makes sure two dispatchers
  never send the same campaign. A campaign of a sender turned off after scheduling is cancelled. Hosting (a timer or
  background service) belongs to the endpoints package.
- `IPushAudienceRegistry`: `RegisterDeviceAsync`, `RemoveDeviceAsync`, `SetPreferenceAsync`, `GetPreferenceAsync`.
- `IPushCampaignEvents`: `ReportOpenedAsync`, `ReportActionAsync`.
- `IFestivalCalendar.Upcoming(from, days)` and the built-in data `IndianStates.All`, `IndiaFestivals.All`.

### How a send chooses recipients (estimate and send share this)

For each recipient the adapter returns (duplicates dropped; for a tenant sender, other tenants' recipients dropped)
whose facts match every condition:

1. `OffersEnabled == false` → skipped `OptedOut`. Opt-out always wins.
2. The sender has `RequireOptIn` and `OffersEnabled != true` → skipped `NotOptedIn`.
3. Devices in the sender's scope, of the kinds the sender reaches (narrowed by the campaign's devices and a `Device`
   condition) → none: skipped `NoDevice`; some, but none in a language a `Language` condition allows: `NoLanguage`.
4. `WeeklyCap` or more campaign pushes sent to this recipient id in the last 7 days **by senders of the same kind**
   (phase 7: platform users and tenant customers never share a count) → `WeeklyCap`.
5. Tenant senders with `WeeklyCapPerTenant`: that many from the same tenant in 7 days → `TenantCap`.

Only `Sent` results count towards caps; test sends are never recorded. Language per device: the person's
preference, then the language the adapter gives, then the device's language, each matched as a BCP 47 tag and then
its shorter forms ("ta-IN" → "ta", "zh-Hans-CN" → "zh-Hans"), then `DefaultLanguage`; text missing in that language
falls back to the default language's text. Time zone for quiet hours: the preference's, the adapter's
(`PushRecipient.TimeZone`), a device's, then `TimeZone`; people inside their quiet hours are held until their window
ends (phase 7).

### What a campaign push carries

Phase 7 ([ADR 0014](adr/0014-phase-7-storage-endpoints-and-campaign-rules.md)): one notification per recipient, per
device kind and language, sent with `SendBatchAsync` in batches of at most the core's `MaxNotificationsPerBatch`, in
chunks of `SendChunkSize` recipients. Android: data only, `Priority = High`, `CollapseKey` = campaign id. iPhone:
title, body, `ImageUrl`, `Sound = "default"` (0.10.2), `Apple.MutableContent = true` on every push. Browser: title, body, `ImageUrl`, and `Link` when the page is a full https address (0.10.2). `Data`
(`CampaignDataKeys`): `campaignId`, `title`, `body` (personalised), `image` (when there is a picture), `imageDark` (when it is a different one),
`link` (a configured key or an https address; in browser pushes with a full https page, the page, written by the provider from `PushNotification.Link`), `url` (browsers: the page to open), `channel`, `openToken`; `test` =
`"1"` on test sends, which carry no `openToken`. A token reported not registered marks the device inactive; lasting
errors add to its failure count, passing ones don't; a success resets it.

## 11. Storage, endpoints and pictures (phase 7, 1 Dec 2026)

Decision record: [ADR 0014](adr/0014-phase-7-storage-endpoints-and-campaign-rules.md). HTTP contract:
[http-api.md](http-api.md).

### Engine additions (`Hexta.PushCampaigns.Campaigns`)

- Model: `PushCampaign.Devices`, `Festival`, `LockedUntil`, `LeaseId`, `CreatedBy`, `ScheduledBy`, `Targeted`,
  `ArchivedTotals`; `CampaignDraft(Name, Contents, Audience, Devices, Festival)`; `CampaignContent` gains `ImageKey`,
  `DarkImageKey`, `DarkImageUrl`; `AudienceCondition.Exclude` (MultiSelect "not in"); `PushRecipient.TimeZone`,
  `PushDevice.Failures` and `TimeZone`, `PushPreference.TimeZone`; `CampaignRecipientResult.Language`, `DeviceKinds`,
  `FailureCategory`; `SkipReason.NoLanguage`; `CampaignEventKind.Delivered`; `CampaignTotals`, `CampaignPage`,
  `CampaignResultPage`, `CampaignBreakdown`, `CampaignReport` (by language, device, day, hour);
  `CampaignSummary.Delivered`, `FailedBy`, `Targeted`; `AudienceEstimate.SkippedOptedOut`, `SkippedCap`;
  `PushAudienceHint`; `CampaignValidationException.Kind` (`CampaignProblemKind`: Invalid, NotFound, Conflict,
  Forbidden).
- Options: `Endpoints` (`OpenTokenKey` required, `OpenTokenDays`, `DevicePolicy`, `ReceiptsPerMinute`), `Dispatcher`
  (`IntervalSeconds`, `LeaseSeconds`, `RetryMinutes`), `Personalisation` (`Token`, `Fact`, `Fallback`, `Fallbacks` per language),
  `ConfirmAudienceAbove`, `LanguageOptions.Direction` and `GetDirection()`, `ImageOptions` (`EnforceAspectRatio`,
  `MinWidth`, `MaxWidth`, `MaxHeight`, `TargetWidth`, `TargetHeight`, `JpegQuality`, `MinJpegQuality`,
  `MaxUploadBytes`); `Retention.ResultsDays` default 90.
- `CampaignOptions.Providers` (`IDictionary<PushDeviceKind, string>`, added on merging ADR 0015): the provider name for a
  kind of device; campaign notifications for that kind use `PushTarget.RoutedDevices`. Empty by default.
- `IPushAudienceSource`: default methods `GetRecipientsAsync(sender, hint, ct)` and `GetDisplayNamesAsync`.
- `IPushCampaignStore`: `DeleteCampaignAsync`, paged `ListCampaignsAsync`, `TryLeaseAsync`, `RenewLeaseAsync`,
  `CompleteSendAsync`, `ReleaseLeaseAsync`, `TryDeferAsync`, `SetTargetedAsync`, `ArchiveResultsAsync`,
  `RecordDeviceOutcomesAsync`, `CountSentSinceAsync(kind, …)`, `GetResultPageAsync`, `GetTotalsAsync`.
- `IPushCampaignService`: `EstimateAsync(…, devices)`, `CreateDraftAsync(sender, draft)`, `UpdateAsync`,
  `DuplicateAsync`, `DeleteAsync`, `ListPageAsync`, `TestSendAsync(sender, id, recipientIds)`, `GetReportAsync`,
  `GetResultPageAsync`, `GetOptionsAsync`. `IPushCampaignDispatcher.ArchiveOldResultsAsync`.
  `IPushCampaignEvents.ReportOpenedByTokenAsync`, `ReportDeliveredByTokenAsync`.
  `IPushAudienceRegistry.RegisterDeviceAsync(…, timeZone, …)`.
- Pictures: `IPushImageStore` (`SaveAsync(PushImageUpload)` → key, `GetUrlAsync(key)` → https address),
  `IPushImageProcessor` (`ProcessAsync(PushImageFile, ImageOptions)`), `PushImageKeys.IsValid`.

### `Hexta.PushCampaigns.EntityFrameworkCore`

```csharp
protected override void OnModelCreating(ModelBuilder modelBuilder) =>
    modelBuilder.ApplyPushCampaigns(this);   // the configured CampaignOptions.Storage (0.10.2); or (StorageOptions) / (CampaignOptions)

services.AddPushCampaigns().AddCampaigns(...).AddEntityFrameworkStore<AppDbContext>();
```

Tables `{prefix}Campaigns`, `{prefix}Results`, `{prefix}Events`, `{prefix}Devices`, `{prefix}Preferences`, with the
indexes the engine needs (weekly cap: results by sender kind, recipient and time; due campaigns: status and time;
devices: unique token hash per scope). The application adds a migration in its own project
(`dotnet ef migrations add PushCampaigns`). Constants: `RecipientIdMaxLength` 200, `TenantIdMaxLength` 100,
`TokenMaxLength` 4,000.

### `Hexta.PushCampaigns.AspNetCore`

- `IPushCallerResolver`: `GetSenderAsync(context, requested, ct)` and `GetAudienceMemberAsync(context, ct)`;
  `PushAudienceMember(Scope, RecipientId)`.
- Builder: `AddCampaignEndpoints<TResolver>()`, `AddCampaignDispatcherService()`, `AddImageStore<TStore>()`,
  `AddLocalFolderImageStore(folder, publicBaseUrl)`, `AddInMemoryImageStore(baseUrl)`.
- `app.MapPushCampaigns(prefix = "/api/push", PushSenderKind? sender = null)` returns the route group.
- `InMemoryPushImageStore`, `LocalFolderPushImageStore` (keys `campaigns/yyyy/MM/{guid}.ext`, https only; the S3 and
  Azure Blob stores use `push-campaigns/yyyy/MM/{guid}.ext` through their `KeyPrefix`).

### `Hexta.PushCampaigns.Images.SkiaSharp`

`builder.AddSkiaSharpImageProcessor()` registers `SkiaSharpPushImageProcessor`.

### `Hexta.PushCampaigns.Images.S3` and `Hexta.PushCampaigns.Images.AzureBlob` (0.10.0, ADR 0017)

- `builder.AddS3ImageStore(IConfiguration)` and `(Action<S3ImageStoreOptions>)`. `S3ImageStoreOptions`: `Bucket`,
  `Region`, `ServiceUrl`, `ForcePathStyle`, `AccessKey`, `SecretKey`, `PublicBaseUrl`, `KeyPrefix`, `SignedUrlDays`, `Client`.
- `builder.AddAzureBlobImageStore(IConfiguration)` and `(Action<AzureBlobImageStoreOptions>)`.
  `AzureBlobImageStoreOptions`: `ConnectionString`, `Container`, `PublicBaseUrl`, `KeyPrefix`, `SignedUrlDays`,
  `ContainerClient`.
- Both replace an earlier `IPushImageStore` and check their options at start-up. The store classes are internal.
- Both have `CheckOnStart` (default false): asks the storage at start-up whether the bucket or container is there.

### Picture storage failures (0.10.0, ADR 0018)

In `Hexta.PushCampaigns.Campaigns`, so a store of the application's own can use them:

- `PushImageStoreException`: `Reason` (`PushImageStoreErrorReason`: `Unknown`, `StorageNotFound`, `AccessDenied`,
  `Unavailable`), `Store` ("S3", "AzureBlob" or null), `ErrorCode` (the storage's own code), `InnerException` (the SDK's error).
- The editor's routes answer 503 for `Unavailable` and 502 for the others, without the details.

### Campaign retry (0.10.0, ADR 0019)

- `DispatcherOptions.RetryMinutes` (0 to 1,440, default 60; 0 turns it off): how long people whose push failed for a
  passing reason are tried again before they are recorded as failed.
- `DispatchReport.Deferred` and `PushCampaign.NotBefore` now also cover campaigns waiting for such a try, not only quiet
  hours. No store method and no column was added.

### Campaigns that throw (0.10.1, ADR 0020)

- `DispatchDueAsync` sends the other due campaigns first, then throws the campaign's exception, or an `AggregateException`
  for several. Cancelling still stops the run at once.

## 12. Fixes from the first product integration (1 Dec 2026)

Found while wiring the packages into the first product. Each closes a gap the product had to work around.

### Devices keep what a registration doesn't say

`IPushCampaignStore.UpsertDeviceAsync` and `IPushAudienceRegistry.RegisterDeviceAsync`: a `null` language or time
zone **keeps** the stored value; an empty string clears it. `PUT /devices` maps a field left out to "keep" and a field
sent as `null` or `""` to "clear". Before, a second registration without them (an older app, or a product mirroring an
older registration table) wiped both.

### Registration rules: fresh registration vs import

- `PushDevice.InactiveSince` (and `IsActive`): set by the store when the provider says a token is no longer registered.
- `IPushCampaignStore.FindDevicesAsync(scope, tokens)`: the devices with those tokens, **active and inactive**,
  whoever they belong to ("is this token known at all").
- `IPushCampaignStore.AddDeviceIfNewAsync(device)` → `bool`: adds only an unknown token.
- `IPushAudienceRegistry.RegisterDeviceAsync`: a fresh registration from the device itself. A known token becomes
  active again with no failures and moves to the caller.
- `IPushAudienceRegistry.ImportDeviceAsync(…)` → `bool`: for imports, one-time copies and mirrors of a product's older
  device table. Adds only unknown tokens; never reactivates a device the provider said is gone, never moves a device to
  another recipient, never changes a known device's language or time zone. Safe to repeat and to run on several
  servers.

Both stores (in-memory and Entity Framework Core) pass the same contract tests. A custom `IPushCampaignStore` must add
the two new members.

### One canonical browser token

`PushDeviceTokens` (core package): `Browser(endpoint, p256dh, auth)`, `TryBrowser(…)`, `TryNormalizeBrowser(token,
out canonical)` and `Normalize(token)`. The canonical form is compact JSON `{"endpoint","keys":{"p256dh","auth"}}`,
the endpoint as `Uri.AbsoluteUri`, the keys trimmed, nothing else. `WebPushSubscription.ToToken()`, `PUT /devices`
(subscription or raw JSON token) and the registry all write it, so one browser is one device. Before,
`ToToken()` wrote the endpoint's original spelling and the endpoint wrote `AbsoluteUri`. Reading: `GetDevicesAsync`
returns one device per subscription (`PushDeviceLists.WithoutDuplicates`, the most recently registered row), and a new
registration removes an older spelling of the same subscription. Removal matches any spelling.

### Open-token key in Development

`Endpoints:OpenTokenKey` is still required in every environment except Development. In Development, the endpoints
package (`AddCampaignEndpoints` or `AddCampaignDispatcherService`) fills a missing key with a random one for the process
and logs a warning: opens and deliveries of pushes sent before a restart, or by another server, can't be reported. A
product no longer needs its own fallback.

### Browsers get the page

`CampaignOptions.LinkBaseUrl` (optional, https) and the data key `CampaignDataKeys.Url` (`url`), on browser pushes
only: an https link as it is, a link key as `LinkBaseUrl` + its path, or the path alone without a base (a service worker
resolves it against its own origin). `link` still carries the key, so existing service workers keep working.
