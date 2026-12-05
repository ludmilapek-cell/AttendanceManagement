using System.Net.Http.Headers;
using AttendanceManagement.Application.Time;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;

namespace AttendanceManagement.Infrastructure.Time;

public static class TimeSourceServiceCollectionExtensions
{
    /// <summary>Named HttpClient and resilience pipeline of the primary provider (timeapi.io).</summary>
    public const string PrimaryClientName = "zurich-time-primary";

    /// <summary>Named HttpClient and resilience pipeline of the secondary provider (time.now).</summary>
    public const string SecondaryClientName = "zurich-time-secondary";

    /// <summary>
    /// Registers <see cref="IZurichTimeSource"/>: the primary provider, then the secondary only when the primary gave
    /// no valid time (<see cref="FailoverZurichTimeSource"/>). Each provider is a named HttpClient with its own copy of
    /// the approved resilience pipeline, from outer to inner: provider budget → retry (exponential backoff with
    /// jitter, transient failures only) → circuit breaker → per-attempt timeout. All values come from configuration
    /// and are validated at startup.
    /// </summary>
    public static IServiceCollection AddExternalZurichTimeSource(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ExternalTimeProviderOptions>()
            .Bind(configuration.GetSection(ExternalTimeProviderOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<ExternalTimeProviderOptions>, ExternalTimeProviderOptionsValidator>());

        AddProviderClient(services, PrimaryClientName, o => o.Primary);
        AddProviderClient(services, SecondaryClientName, o => o.Secondary);

        services.AddTransient(sp => new TimeApiIoClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(PrimaryClientName),
            Settings(sp).Primary,
            sp.GetRequiredService<ILoggerFactory>()));
        services.AddTransient(sp => new TimeNowClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(SecondaryClientName),
            Settings(sp).Secondary,
            sp.GetRequiredService<ILoggerFactory>()));
        services.AddTransient<IZurichTimeSource, FailoverZurichTimeSource>();

        return services;
    }

    private static ExternalTimeProviderOptions Settings(IServiceProvider sp) =>
        sp.GetRequiredService<IOptions<ExternalTimeProviderOptions>>().Value;

    private static void AddProviderClient(
        IServiceCollection services, string name, Func<ExternalTimeProviderOptions, ExternalTimeEndpointOptions> select)
    {
        var builder = services.AddHttpClient(name, (sp, client) =>
        {
            client.BaseAddress = select(Settings(sp)).BaseUrl;
            client.Timeout = Timeout.InfiniteTimeSpan; // the resilience pipeline owns all timeouts
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            // "Now" must never come from a cache (CDN, proxy): ask every hop to go to the origin.
            client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
            client.DefaultRequestHeaders.Pragma.Add(new NameValueHeaderValue("no-cache"));
        });

        // Never write request/response header values to the logs.
        builder.RedactLoggedHeaders(_ => true);

        // A separate pipeline name per provider gives each provider its own circuit breaker.
        builder.AddResilienceHandler(name, (pipeline, context) =>
        {
            var endpoint = select(Settings(context.ServiceProvider));
            var logger = context.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(TimeSourceLog.CategoryName);
            var provider = endpoint.ProviderName;
            var r = endpoint.Resilience;

            pipeline.AddTimeout(new HttpTimeoutStrategyOptions { Timeout = r.TotalTimeout, Name = "provider-budget" });

            if (r.MaxRetryAttempts > 0)
            {
                pipeline.AddRetry(new HttpRetryStrategyOptions
                {
                    Name = "retry",
                    MaxRetryAttempts = r.MaxRetryAttempts,
                    Delay = r.BaseDelay,
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = true,
                    ShouldRetryAfterHeader = false, // keep the worst case bounded by our own settings
                    OnRetry = args =>
                    {
                        TimeSourceLog.AttemptFailed(logger, provider, args.AttemptNumber + 1, Describe(args.Outcome),
                            args.RetryDelay.TotalMilliseconds);
                        return default;
                    },
                });
            }

            pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
            {
                Name = "circuit-breaker",
                FailureRatio = r.CircuitBreaker.FailureRatio,
                MinimumThroughput = r.CircuitBreaker.MinimumThroughput,
                SamplingDuration = r.CircuitBreaker.SamplingDuration,
                BreakDuration = r.CircuitBreaker.BreakDuration,
                OnOpened = args =>
                {
                    TimeSourceLog.CircuitOpened(logger, provider, args.BreakDuration.TotalMilliseconds, Describe(args.Outcome));
                    return default;
                },
                OnHalfOpened = _ =>
                {
                    TimeSourceLog.CircuitHalfOpened(logger, provider);
                    return default;
                },
                OnClosed = _ =>
                {
                    TimeSourceLog.CircuitClosed(logger, provider);
                    return default;
                },
            });

            pipeline.AddTimeout(new HttpTimeoutStrategyOptions { Timeout = r.AttemptTimeout, Name = "attempt-timeout" });
        });
    }

    private static string Describe(Outcome<HttpResponseMessage> outcome) =>
        outcome.Exception is { } ex ? ex.GetType().Name : $"HTTP {(int?)outcome.Result?.StatusCode}";
}
