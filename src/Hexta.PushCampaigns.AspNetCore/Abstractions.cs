using Hexta.PushCampaigns.Campaigns;
using Microsoft.AspNetCore.Http;

namespace Hexta.PushCampaigns.AspNetCore;

/// <summary>
/// The application tells the endpoints who is calling. The application's own authentication has already run; this
/// maps its signed-in user to the package's terms. Registered scoped, so it may use the application's database.
/// </summary>
public interface IPushCallerResolver
{
    /// <summary>
    /// The sender for the campaign editor's routes: the platform (with the person's user id) or a tenant (with its id
    /// and the person's user id). Null when the caller may not send campaigns (the route answers 403). The endpoints
    /// then also require the sender's configured policy (<see cref="SenderOptions.Policy"/>).
    /// </summary>
    /// <param name="context">The request.</param>
    /// <param name="requested">
    /// The kind of sender the route is for (fixed by <c>MapPushCampaigns(prefix, sender)</c>, or asked for with the
    /// <c>X-Push-Sender</c> header), or null to choose. A person who is both a platform admin and a tenant owner gets
    /// the one asked for; return null when they are not that kind of sender.
    /// </param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The sender, or null.</returns>
    ValueTask<PushSender?> GetSenderAsync(HttpContext context, PushSenderKind? requested, CancellationToken cancellationToken);

    /// <summary>
    /// Who the caller is as a recipient, for the device, preference and action routes: one of the application's
    /// users (<see cref="AudienceScope.Users"/>) or one tenant's customer (<see cref="AudienceScope.CustomersOf"/>).
    /// Null when the caller can't receive campaigns (the route answers 403).
    /// </summary>
    /// <param name="context">The request.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The recipient, or null.</returns>
    ValueTask<PushAudienceMember?> GetAudienceMemberAsync(HttpContext context, CancellationToken cancellationToken);
}

/// <summary>A caller as a recipient of campaigns.</summary>
/// <param name="Scope">The application's users, or one tenant's customers.</param>
/// <param name="RecipientId">The caller's id in that scope (the same id the audience adapter gives).</param>
public sealed record PushAudienceMember(AudienceScope Scope, string RecipientId);
