using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.Features;
using Synq.Common.Errors;
using Synq.Common.Http;

namespace Synq.Gateway;

/// <summary>
/// Gateway limitai (P-04, Synq.yaml „Limits“, NFR-004):
/// <list type="bullet">
/// <item>300 užklausų per minutę vienai sesijai → 429 RATE_LIMITED + Retry-After. Sesija imama iš <c>X-Session-Id</c>,
/// kurį nustato tik <see cref="SessionValidationMiddleware"/> (kliento atsiųsta kopija ištrinama), todėl limito apeiti neįmanoma.
/// Vieši endpoint'ai (registracija, prisijungimas) sesijos neturi – prisijungimą riboja Auth.</item>
/// <item>Užklausos kūnas &gt; 64 KiB → 413 PAYLOAD_TOO_LARGE.</item>
/// <item>Servisas neatsako per 10 s → 504 GATEWAY_TIMEOUT: YARP <c>HttpRequest.ActivityTimeout</c> kiekvienam klasteriui (appsettings).
/// WebSocket'as eina per atskirą klasterį <c>messaging-ws</c> su 60 s – heartbeat kas 10 s, todėl 10 s riba jį nutrauktų.</item>
/// <item>Nėra sveikos messaging instancijos → YARP 503 (<c>AvailableDestinationsPolicy: HealthyAndUnknown</c>, ne numatytasis
/// „panic“ režimas, kuris siųstų į neveikiančias ir grąžintų 502) + čia pridedamas Retry-After: 5.</item>
/// </list>
/// </summary>
public static class Limits
{
    public const int RequestsPerMinute = 300;
    public const long MaxBodyBytes = 64 * 1024;
    public const int UnavailableRetryAfterSeconds = 5;

    public static IServiceCollection AddGatewayLimits(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                context.Request.Headers[SynqHeaders.SessionId].ToString() is { Length: > 0 } sessionId
                    ? RateLimitPartition.GetFixedWindowLimiter(sessionId, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = RequestsPerMinute,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    })
                    : RateLimitPartition.GetNoLimiter(""));
            // Išimtį pagauna ExceptionMiddleware ir parašo klaidą su Retry-After.
            options.OnRejected = (context, _) => throw new ApiException(ErrorCodes.RateLimited,
                retryAfterSeconds: context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                    ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                    : 60);
        });
        return services;
    }

    /// <summary>Kviesti po sesijos patikros (reikia X-Session-Id) ir prieš MapReverseProxy.</summary>
    public static WebApplication UseGatewayLimits(this WebApplication app)
    {
        app.Use((context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                if (context.Response.StatusCode == StatusCodes.Status503ServiceUnavailable
                    && !context.Response.Headers.ContainsKey("Retry-After"))
                    context.Response.Headers.RetryAfter = UnavailableRetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
                return Task.CompletedTask;
            });

            if (context.Request.ContentLength > MaxBodyBytes)
                throw new ApiException(ErrorCodes.PayloadTooLarge);
            // Be Content-Length (chunked) – riboja Kestrel skaitant kūną.
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodySize)
                bodySize.MaxRequestBodySize = MaxBodyBytes;
            return next(context);
        });
        app.UseRateLimiter();
        return app;
    }
}
