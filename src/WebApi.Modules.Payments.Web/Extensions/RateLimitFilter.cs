using soft.square.net.WebApi.Modules.Payments.UseCases;

namespace soft.square.net.WebApi.Modules.Payments.Web.Extensions;

/// <summary>The filter over a <see cref="RateLimiter"/>: 429 with Retry-After when a caller is over its share.</summary>
public sealed class RateLimitFilter(string name, RateLimiter limiter) : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var id = http.GetRouteValue("id") as string ?? http.GetRouteValue("provider") as string ?? "";
        var key = $"{name}|{http.Connection.RemoteIpAddress}|{id}";
        if (limiter.TryAcquire(key)) return next(context);
        http.Response.Headers.RetryAfter = limiter.RetryAfterSeconds(key).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return ValueTask.FromResult<object?>(Results.Problem("Too many requests; try again shortly.", statusCode: StatusCodes.Status429TooManyRequests));
    }
}
