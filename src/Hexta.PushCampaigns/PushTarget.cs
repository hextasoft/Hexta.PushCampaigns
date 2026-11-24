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

    /// <summary>Creates a target for many devices.</summary>
    /// <param name="tokens">The devices' registration tokens. Duplicates are sent once.</param>
    /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
    public static DeviceListTarget Devices(IEnumerable<string> tokens) => new(tokens);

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

    /// <summary>The device's registration token.</summary>
    public string Token { get; }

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

    /// <summary>The devices' registration tokens, as given.</summary>
    public IReadOnlyList<string> Tokens { get; }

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
