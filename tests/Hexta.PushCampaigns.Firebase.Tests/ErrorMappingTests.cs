using System.Net;
using System.Net.Http.Headers;
using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Hexta.PushCampaigns.Firebase.Internal;

namespace Hexta.PushCampaigns.Firebase.Tests;

public sealed class ErrorMappingTests
{
    [Theory]
    [InlineData(MessagingErrorCode.Unregistered, PushErrorCategory.TokenNotRegistered, true, false, false)]
    [InlineData(MessagingErrorCode.SenderIdMismatch, PushErrorCategory.TokenNotRegistered, true, false, false)]
    [InlineData(MessagingErrorCode.InvalidArgument, PushErrorCategory.ProviderRejected, false, false, false)]
    [InlineData(MessagingErrorCode.QuotaExceeded, PushErrorCategory.RateLimited, false, true, false)]
    [InlineData(MessagingErrorCode.Unavailable, PushErrorCategory.ProviderUnavailable, false, true, true)]
    [InlineData(MessagingErrorCode.Internal, PushErrorCategory.ProviderUnavailable, false, true, false)]
    [InlineData(MessagingErrorCode.ThirdPartyAuthError, PushErrorCategory.AuthenticationFailed, false, false, false)]
    public void Every_messaging_error_code_is_mapped(
        MessagingErrorCode code, PushErrorCategory category, bool removeToken, bool retryable, bool providerRetried)
    {
        var error = FirebaseErrorMapper.Map(new FirebaseFailure(code, ErrorCode.Unknown, 400, null, false));
        var delivery = PushDelivery.Failure("token", error);

        Assert.Equal(category, error.Category);
        Assert.Equal(code.ToString(), error.ProviderCode);
        Assert.Equal(removeToken, delivery.ShouldRemoveToken);
        Assert.Equal(retryable, error.IsRetryable);
        Assert.Equal(providerRetried, error.ProviderRetried);
    }

    [Fact]
    public void Every_messaging_error_code_in_the_sdk_has_a_mapping()
    {
        foreach (var code in Enum.GetValues<MessagingErrorCode>())
        {
            var error = FirebaseErrorMapper.Map(new FirebaseFailure(code, ErrorCode.Unknown, 400, null, false));
            Assert.NotEqual(PushErrorCategory.Unknown, error.Category);
        }
    }

    [Fact]
    public void Quota_exceeded_without_retry_after_assumes_sixty_seconds()
    {
        var error = FirebaseErrorMapper.Map(new FirebaseFailure(MessagingErrorCode.QuotaExceeded, ErrorCode.ResourceExhausted, 429, null, false));

        Assert.Equal(TimeSpan.FromSeconds(60), error.RetryAfter);
        Assert.True(error.IsRetryable);
    }

    [Fact]
    public void Quota_exceeded_uses_the_retry_after_header_when_given()
    {
        var error = FirebaseErrorMapper.Map(new FirebaseFailure(MessagingErrorCode.QuotaExceeded, ErrorCode.ResourceExhausted, 429, TimeSpan.FromSeconds(5), false));

        Assert.Equal(TimeSpan.FromSeconds(5), error.RetryAfter);
    }

    [Theory]
    [InlineData(ErrorCode.InvalidArgument, PushErrorCategory.ProviderRejected, false)]
    [InlineData(ErrorCode.FailedPrecondition, PushErrorCategory.ProviderRejected, false)]
    [InlineData(ErrorCode.OutOfRange, PushErrorCategory.ProviderRejected, false)]
    [InlineData(ErrorCode.NotFound, PushErrorCategory.ProviderRejected, false)]
    [InlineData(ErrorCode.Conflict, PushErrorCategory.ProviderRejected, false)]
    [InlineData(ErrorCode.AlreadyExists, PushErrorCategory.ProviderRejected, false)]
    [InlineData(ErrorCode.Unauthenticated, PushErrorCategory.AuthenticationFailed, false)]
    [InlineData(ErrorCode.PermissionDenied, PushErrorCategory.AuthorizationFailed, false)]
    [InlineData(ErrorCode.ResourceExhausted, PushErrorCategory.RateLimited, true)]
    [InlineData(ErrorCode.Unavailable, PushErrorCategory.ProviderUnavailable, true)]
    [InlineData(ErrorCode.Internal, PushErrorCategory.ProviderUnavailable, true)]
    [InlineData(ErrorCode.DataLoss, PushErrorCategory.ProviderUnavailable, true)]
    [InlineData(ErrorCode.Aborted, PushErrorCategory.ProviderUnavailable, true)]
    [InlineData(ErrorCode.DeadlineExceeded, PushErrorCategory.Timeout, true)]
    [InlineData(ErrorCode.Cancelled, PushErrorCategory.Unknown, false)]
    [InlineData(ErrorCode.Unknown, PushErrorCategory.Unknown, false)]
    public void Errors_without_a_messaging_code_use_the_platform_code(ErrorCode code, PushErrorCategory category, bool retryable)
    {
        var error = FirebaseErrorMapper.Map(Failures.Platform(code));

        Assert.Equal(category, error.Category);
        Assert.Equal(retryable, error.IsRetryable);
        Assert.Equal(code.ToString(), error.ProviderCode);
        Assert.False(PushDelivery.Failure("t", error).ShouldRemoveToken);
    }

    [Fact]
    public void Http_503_without_a_messaging_code_was_already_retried_by_the_sdk()
    {
        Assert.True(FirebaseErrorMapper.Map(Failures.Platform(ErrorCode.Unavailable, 503)).ProviderRetried);
        Assert.False(FirebaseErrorMapper.Map(Failures.Platform(ErrorCode.Unavailable)).ProviderRetried);
        Assert.Equal(TimeSpan.FromSeconds(60), FirebaseErrorMapper.Map(Failures.Platform(ErrorCode.ResourceExhausted, 429)).RetryAfter);
    }

    [Theory]
    [InlineData(ErrorCode.Unavailable, PushErrorCategory.NetworkFailure)]
    [InlineData(ErrorCode.Unknown, PushErrorCategory.NetworkFailure)]
    [InlineData(ErrorCode.DeadlineExceeded, PushErrorCategory.Timeout)]
    public void Transport_failures_are_marked_as_already_retried(ErrorCode code, PushErrorCategory category)
    {
        var error = FirebaseErrorMapper.Map(new FirebaseFailure(null, code, null, null, IsTransportFailure: true));

        Assert.Equal(category, error.Category);
        Assert.True(error.IsRetryable);
        Assert.True(error.ProviderRetried);
    }

    [Fact]
    public void Failure_is_read_from_a_real_sdk_exception_with_its_http_response()
    {
        using var response = Failures.Response(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7));

        var failure = FirebaseFailure.From(
            Failures.Exception(ErrorCode.ResourceExhausted, MessagingErrorCode.QuotaExceeded, response: response),
            DateTimeOffset.UtcNow);

        Assert.Equal(MessagingErrorCode.QuotaExceeded, failure.MessagingCode);
        Assert.Equal(ErrorCode.ResourceExhausted, failure.PlatformCode);
        Assert.Equal(429, failure.HttpStatus);
        Assert.Equal(TimeSpan.FromSeconds(7), failure.RetryAfter);
        Assert.False(failure.IsTransportFailure);
    }

    [Fact]
    public void Retry_after_given_as_a_date_becomes_a_wait_and_is_never_negative()
    {
        var now = new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero);
        using var later = Failures.Response(HttpStatusCode.ServiceUnavailable);
        later.Headers.RetryAfter = new RetryConditionHeaderValue(now.AddSeconds(30));
        using var past = Failures.Response(HttpStatusCode.ServiceUnavailable);
        past.Headers.RetryAfter = new RetryConditionHeaderValue(now.AddSeconds(-30));

        Assert.Equal(TimeSpan.FromSeconds(30), FirebaseFailure.From(Failures.Exception(ErrorCode.Unavailable, response: later), now).RetryAfter);
        Assert.Equal(TimeSpan.Zero, FirebaseFailure.From(Failures.Exception(ErrorCode.Unavailable, response: past), now).RetryAfter);
    }

    [Fact]
    public void A_connection_failure_is_a_transport_failure()
    {
        var failure = FirebaseFailure.From(
            Failures.Exception(ErrorCode.Unavailable, inner: new HttpRequestException("Connection refused")),
            DateTimeOffset.UtcNow);

        Assert.True(failure.IsTransportFailure);
        Assert.Null(failure.HttpStatus);
        Assert.Null(failure.MessagingCode);
        Assert.Equal(PushErrorCategory.NetworkFailure, FirebaseErrorMapper.Map(failure).Category);
    }

    [Fact]
    public void Error_messages_never_repeat_firebase_text()
    {
        var failure = FirebaseFailure.From(
            Failures.Exception(ErrorCode.InvalidArgument, MessagingErrorCode.InvalidArgument),
            DateTimeOffset.UtcNow);

        Assert.DoesNotContain("may contain a token", FirebaseErrorMapper.Map(failure).Message, StringComparison.Ordinal);
    }
}
