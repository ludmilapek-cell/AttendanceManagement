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
    public const string ResiliencePipelineName = "zurich-time";

    /// <summary>
    /// Registers <see cref="IZurichTimeSource"/> as a typed HttpClient with the approved resilience pipeline,
    /// from outer to inner: total timeout → retry (exponential backoff with jitter, transient failures only)
    /// → circuit breaker → per-attempt timeout. All values come from configuration and are validated at startup.
    /// </summary>
    public static IHttpClientBuilder AddExternalZurichTimeSource(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ExternalTimeProviderOptions>()
            .Bind(configuration.GetSection(ExternalTimeProviderOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<ExternalTimeProviderOptions>, ExternalTimeProviderOptionsValidator>());

        var builder = services.AddHttpClient<IZurichTimeSource, TimeApiIoClient>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<ExternalTimeProviderOptions>>().Value;
            client.BaseAddress = options.BaseUrl;
            client.Timeout = Timeout.InfiniteTimeSpan; // the resilience pipeline owns all timeouts
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        });

        // Never write request/response header values to the logs.
        builder.RedactLoggedHeaders(_ => true);

        builder.AddResilienceHandler(ResiliencePipelineName, static (pipeline, context) =>
        {
            var options = context.ServiceProvider.GetRequiredService<IOptions<ExternalTimeProviderOptions>>().Value;
            var logger = context.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(TimeSourceLog.CategoryName);
            var provider = options.ProviderName;
            var r = options.Resilience;

            pipeline.AddTimeout(new HttpTimeoutStrategyOptions { Timeout = r.TotalTimeout, Name = "total-timeout" });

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

        return builder;
    }

    private static string Describe(Outcome<HttpResponseMessage> outcome) =>
        outcome.Exception is { } ex ? ex.GetType().Name : $"HTTP {(int?)outcome.Result?.StatusCode}";
}
