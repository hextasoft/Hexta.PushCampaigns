using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Hexta.PushCampaigns.WebPush.Internal;

/// <summary>
/// Builds the JSON a service worker receives (ADR 0012, decision 5). A visible notification is
/// <c>{"notification":{"title","body","icon","image","badge","tag","requireInteraction","data":{…}}}</c>, which
/// Angular's service worker shows as is (a tap opens <c>data.onActionClick.default.url</c>) and any other service
/// worker reads from <c>event.data.json().notification</c>. A data-only notification is <c>{"data":{…}}</c>.
/// </summary>
internal static class WebPushPayload
{
    /// <summary>Angular's service worker reads the tap action from this data key, so applications can't use it.</summary>
    public const string ActionClickKey = "onActionClick";

    // Text in Tamil, Hindi and other scripts is written as UTF-8, not as \uXXXX escapes, which would double its size
    // against the 3,993-byte limit. The JSON goes into an encrypted push body parsed by JSON.parse, never into HTML,
    // so the relaxed encoder is safe here.
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static byte[] Build(PushNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            if (IsDataOnly(notification))
            {
                WriteData(writer, notification);
            }
            else
            {
                writer.WriteStartObject("notification");
                WriteIfSet(writer, "title", notification.Title);
                WriteIfSet(writer, "body", notification.Body);
                WriteIfSet(writer, "icon", notification.Web?.Icon?.AbsoluteUri);
                WriteIfSet(writer, "image", notification.ImageUrl?.AbsoluteUri);
                WriteIfSet(writer, "badge", notification.Web?.Badge?.AbsoluteUri);
                WriteIfSet(writer, "tag", notification.CollapseKey);
                if (notification.Web?.RequireInteraction == true)
                {
                    writer.WriteBoolean("requireInteraction", true);
                }

                if (notification.Data.Count > 0 || notification.Link is not null)
                {
                    WriteData(writer, notification);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Same rule as the core: no title, body or image means a data-only (silent) message.</summary>
    public static bool IsDataOnly(PushNotification notification) =>
        notification.Title is null && notification.Body is null && notification.ImageUrl is null;

    private static void WriteData(Utf8JsonWriter writer, PushNotification notification)
    {
        writer.WriteStartObject("data");
        foreach (var (key, value) in notification.Data)
        {
            writer.WriteString(key, value);
        }

        if (notification.Link is { } link)
        {
            var url = link.OriginalString;
            writer.WriteString(PushNotification.LinkDataKey, url);
            writer.WriteStartObject(ActionClickKey);
            writer.WriteStartObject("default");
            writer.WriteString("operation", "navigateLastFocusedOrOpen");
            writer.WriteString("url", url);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static void WriteIfSet(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(name, value);
        }
    }
}
