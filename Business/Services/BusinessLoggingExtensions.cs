using Business.Contracts.Logging;
using Business.Services.Logging;
using Business.Services.Logging.Filters;
using Business.Services.Logging.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Business.Services
{
    /// <summary>
    /// Registers the Business layer logging components so WebApi and UI share one setup.
    /// 
    /// Usage in Program.cs:
    ///   builder.Services.ConfigureBusinessLogging();   // before builder.Build()
    ///   app.UseBusinessLogging();                      // early in the pipeline
    /// </summary>
    public static class BusinessLoggingExtensions
    {
        /// <summary>
        /// Registers the logging services. Must be called before builder.Build().
        /// </summary>
        public static IServiceCollection ConfigureBusinessLogging(this IServiceCollection services)
        {
            if (services == null)
                throw new ArgumentNullException(nameof(services));

            // Required: the global filter is added with options.Filters.AddService(typeof(ExceptionLoggingFilter)),
            // which resolves it from DI on every request. Without this line the first request fails.
            services.AddScoped<ExceptionLoggingFilter>();

            services.AddScoped<IRateLimitEventLogger, RateLimitEventLogger>();
            services.AddScoped<IContextEnricher, HttpContextEnricher>();

            // Stateless, so one instance for the whole app.
            services.AddSingleton<SecurityEventFilter>();

            return services;
        }

        /// <summary>
        /// Adds the HTTP context enrichment middleware (email, IP, client info for log events).
        /// Call it early in the pipeline.
        /// </summary>
        public static WebApplication UseBusinessLogging(this WebApplication app)
        {
            if (app == null)
                throw new ArgumentNullException(nameof(app));

            app.Use(async (context, next) =>
            {
                //var log = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Pipeline.Enricher");
                //log.LogInformation(">>> [1] UseBusinessLogging: BEFORE next");

                var enricher = context.RequestServices.GetRequiredService<IContextEnricher>();
                await enricher.EnrichContextAsync(context);
                await next();

                //log.LogInformation("<<< [1] UseBusinessLogging: AFTER next");
            });

            return app;
        }
    }
}













