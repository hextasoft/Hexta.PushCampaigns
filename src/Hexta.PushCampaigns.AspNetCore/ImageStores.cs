using System.Collections.Concurrent;
using Hexta.PushCampaigns.Campaigns;

namespace Hexta.PushCampaigns.AspNetCore;

/// <summary>
/// Keeps uploaded pictures in memory, for tests and samples. Addresses are <c>{baseUrl}/{key}</c>; nothing serves
/// them, so phones can't download them. Thread-safe; lost when the process stops.
/// </summary>
public sealed class InMemoryPushImageStore : IPushImageStore
{
    private readonly ConcurrentDictionary<string, (byte[] Content, string ContentType)> _images = new(StringComparer.Ordinal);
    private readonly Uri _baseUrl;

    /// <summary>Creates the store.</summary>
    /// <param name="baseUrl">The https address the keys are added to.</param>
    /// <exception cref="ArgumentException">The address is not https.</exception>
    public InMemoryPushImageStore(Uri baseUrl)
    {
        _baseUrl = LocalFolderPushImageStore.CheckBase(baseUrl);
    }

    /// <summary>The pictures kept, by key.</summary>
    public IReadOnlyDictionary<string, (byte[] Content, string ContentType)> Images => _images;

    /// <inheritdoc />
    public async Task<string> SaveAsync(PushImageUpload upload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);
        using var copy = new MemoryStream();
        await upload.Content.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
        var key = LocalFolderPushImageStore.NewKey(upload.Extension);
        _images[key] = (copy.ToArray(), upload.ContentType);
        return key;
    }

    /// <inheritdoc />
    public Task<Uri> GetUrlAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(new Uri(_baseUrl, key));
}

/// <summary>
/// Keeps uploaded pictures in a folder that the application serves over https (for example with
/// <c>app.UseStaticFiles</c> on that folder, or behind a CDN). For a single server or a shared disk; products with
/// several servers use object storage (Cloudflare R2, Amazon S3) through their own <see cref="IPushImageStore"/>.
/// Keys are new GUIDs, never made from campaign text, and pictures are never deleted by the package.
/// </summary>
public sealed class LocalFolderPushImageStore : IPushImageStore
{
    private readonly string _folder;
    private readonly Uri _baseUrl;

    /// <summary>Creates the store.</summary>
    /// <param name="folder">The folder to write to (created if missing).</param>
    /// <param name="publicBaseUrl">The https address the folder is served at.</param>
    /// <exception cref="ArgumentException">The folder is empty or the address is not https.</exception>
    public LocalFolderPushImageStore(string folder, Uri publicBaseUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        _folder = Path.GetFullPath(folder);
        _baseUrl = CheckBase(publicBaseUrl);
    }

    /// <inheritdoc />
    public async Task<string> SaveAsync(PushImageUpload upload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);
        var key = NewKey(upload.Extension);
        var path = Path.GetFullPath(Path.Combine(_folder, key.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(_folder, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The picture key leaves the folder.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await using (file.ConfigureAwait(false))
        {
            await upload.Content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
        }

        return key;
    }

    /// <inheritdoc />
    public Task<Uri> GetUrlAsync(string key, CancellationToken cancellationToken)
    {
        if (!PushImageKeys.IsValid(key))
        {
            throw new ArgumentException("Not a picture key.", nameof(key));
        }

        return Task.FromResult(new Uri(_baseUrl, key));
    }

    /// <summary>A unique key: "campaigns/yyyy/MM/{guid}{extension}".</summary>
    internal static string NewKey(string extension)
    {
        var safe = extension is ".jpg" or ".png" or ".webp" ? extension : ".bin";
        var now = DateTime.UtcNow;
        return FormattableString.Invariant($"campaigns/{now:yyyy}/{now:MM}/{Guid.NewGuid():N}{safe}");
    }

    internal static Uri CheckBase(Uri baseUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        if (!baseUrl.IsAbsoluteUri || baseUrl.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("Pictures must be served over https.", nameof(baseUrl));
        }

        return baseUrl.AbsoluteUri.EndsWith('/') ? baseUrl : new Uri(baseUrl.AbsoluteUri + "/");
    }
}
