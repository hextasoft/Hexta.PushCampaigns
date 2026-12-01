namespace Hexta.PushCampaigns;

/// <summary>
/// Who receives a notification: one device, many devices, a topic or a condition.
/// </summary>
/// <remarks>
/// The set of target types is closed: only this library can add new ones, so providers can handle every case.
/// New target types may be added in minor versions; a provider that does not know a target reports it as
/// <see cref="PushErrorCategory.NotSupported"/>. <see cref="object.ToString"/> never prints tokens, topic names or
/// conditions, because they can identify people.
/// </remarks>
public abstract record PushTarget
{
    private protected PushTarget()
    {
    }

    /// <summary>Creates a target for one device.</summary>
    /// <param name="token">The device's registration token from the provider.</param>
    /// <exception cref="ArgumentNullException"><paramref name="token"/> is null.</exception>
    public static DeviceTarget Device(string token) => new(token);

    /// <summary>Creates a target for one device, sent through the named provider (ADR 0015).</summary>
    /// <param name="token">The device's registration token from the provider.</param>
    /// <param name="provider">
    /// The name of the provider that issued the token, for example "Firebase" or "WebPush"; null for the default provider.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="token"/> is null.</exception>
    public static DeviceTarget Device(string token, string? provider) => new(token, provider);

    /// <summary>Creates a target for many devices.</summary>
    /// <param name="tokens">The devices' registration tokens. Duplicates are sent once.</param>
    /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
    public static DeviceListTarget Devices(IEnumerable<string> tokens) => new(tokens);

    /// <summary>
    /// Creates a target for many devices, each sent through the provider it names, so one notification can reach phones
    /// and browsers at once (ADR 0015). Devices that name no provider go to the default provider.
    /// </summary>
    /// <param name="devices">The devices. A token listed twice for the same provider is sent once.</param>
    /// <exception cref="ArgumentNullException"><paramref name="devices"/> or one of its items is null.</exception>
    public static DeviceListTarget RoutedDevices(IEnumerable<DeviceToken> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        var list = devices as IReadOnlyCollection<DeviceToken> ?? devices.ToArray();
        var tokens = new string[list.Count];
        var providers = new string?[list.Count];
        var index = 0;
        foreach (var device in list)
        {
            ArgumentNullException.ThrowIfNull(device, nameof(devices));
            tokens[index] = device.Token;
            providers[index] = device.Provider;
            index++;
        }

        return new DeviceListTarget(tokens, providers);
    }

    /// <summary>Creates a target for every device subscribed to a topic.</summary>
    /// <param name="name">The topic name, without any "/topics/" prefix.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    public static TopicTarget Topic(string name) => new(name);

    /// <summary>Creates a target for devices matching a topic expression.</summary>
    /// <param name="expression">For example <c>'offers' in topics &amp;&amp; 'english' in topics</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="expression"/> is null.</exception>
    public static ConditionTarget Condition(string expression) => new(expression);

    /// <summary>A short name for the kind of target, used in logs and traces ("device", "devices", "topic", "condition").</summary>
    internal abstract string Kind { get; }
}

/// <summary>One device, identified by its provider registration token.</summary>
public sealed record DeviceTarget : PushTarget
{
    /// <summary>Creates a target for one device.</summary>
    /// <param name="token">The device's registration token from the provider.</param>
    /// <exception cref="ArgumentNullException"><paramref name="token"/> is null.</exception>
    public DeviceTarget(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        Token = token;
    }

    /// <summary>Creates a target for one device, sent through the named provider (ADR 0015).</summary>
    /// <param name="token">The device's registration token from the provider.</param>
    /// <param name="provider">The name of the provider that issued the token; null for the default provider.</param>
    /// <exception cref="ArgumentNullException"><paramref name="token"/> is null.</exception>
    public DeviceTarget(string token, string? provider)
        : this(token)
    {
        Provider = provider;
    }

    /// <summary>The device's registration token.</summary>
    public string Token { get; }

    /// <summary>
    /// The name of the provider to send through (matched with <see cref="IPushNotificationProvider.Name"/>, ignoring
    /// case), or null for the default provider. Only needed when several providers are registered.
    /// </summary>
    public string? Provider { get; }

    internal override string Kind => "device";

    /// <summary>Returns "Device". The token is never included.</summary>
    public override string ToString() => "Device";
}

/// <summary>Many devices. Duplicate tokens are sent once; the result has one delivery per distinct token.</summary>
public sealed record DeviceListTarget : PushTarget
{
    /// <summary>Creates a target for many devices.</summary>
    /// <param name="tokens">The devices' registration tokens. A list is used as given, not copied.</param>
    /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
    public DeviceListTarget(IEnumerable<string> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        Tokens = tokens as IReadOnlyList<string> ?? tokens.ToArray();
    }

    internal DeviceListTarget(IReadOnlyList<string> tokens, IReadOnlyList<string?> providers)
    {
        Tokens = tokens;
        Providers = providers;
    }

    /// <summary>The devices' registration tokens, as given.</summary>
    public IReadOnlyList<string> Tokens { get; }

    /// <summary>
    /// For a target made with <see cref="PushTarget.RoutedDevices"/>: the provider name for each token, at the same
    /// index as <see cref="Tokens"/> (a null entry goes to the default provider). Null when the target was made from
    /// plain tokens, which all go to the default provider.
    /// </summary>
    public IReadOnlyList<string?>? Providers { get; }

    internal override string Kind => "devices";

    /// <summary>Returns "Devices (count: N)". Tokens are never included.</summary>
    public override string ToString() => $"Devices (count: {Tokens.Count})";
}

/// <summary>Every device subscribed to a topic, where the provider supports topics.</summary>
public sealed record TopicTarget : PushTarget
{
    /// <summary>Creates a topic target.</summary>
    /// <param name="name">The topic name, without any "/topics/" prefix.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    public TopicTarget(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        Name = name;
    }

    /// <summary>The topic name.</summary>
    public string Name { get; }

    internal override string Kind => "topic";

    /// <summary>Returns "Topic". The name is never included.</summary>
    public override string ToString() => "Topic";
}

/// <summary>Devices matching a topic expression, where the provider supports conditions.</summary>
public sealed record ConditionTarget : PushTarget
{
    /// <summary>Creates a condition target.</summary>
    /// <param name="expression">For example <c>'offers' in topics &amp;&amp; 'english' in topics</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="expression"/> is null.</exception>
    public ConditionTarget(string expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        Expression = expression;
    }

    /// <summary>The condition expression.</summary>
    public string Expression { get; }

    internal override string Kind => "condition";

    /// <summary>Returns "Condition". The expression is never included.</summary>
    public override string ToString() => "Condition";
}

/// <summary>
/// A device token and the name of the provider that issued it, for <see cref="PushTarget.RoutedDevices"/> (ADR 0015).
/// </summary>
/// <remarks><see cref="ToString"/> never prints the token.</remarks>
public sealed record DeviceToken
{
    /// <summary>Creates a device token.</summary>
    /// <param name="token">The device's registration token from the provider.</param>
    /// <param name="provider">
    /// The provider's name, for example "Firebase" for phones or "WebPush" for browsers; null for the default provider.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="token"/> is null.</exception>
    public DeviceToken(string token, string? provider)
    {
        ArgumentNullException.ThrowIfNull(token);
        Token = token;
        Provider = provider;
    }

    /// <summary>The device's registration token.</summary>
    public string Token { get; }

    /// <summary>The provider's name (matched ignoring case), or null for the default provider.</summary>
    public string? Provider { get; }

    /// <summary>Returns "DeviceToken" and the provider name. The token is never included.</summary>
    /// <returns>A description without the token.</returns>
    public override string ToString() => Provider is null ? "DeviceToken" : $"DeviceToken ({Provider})";
}
