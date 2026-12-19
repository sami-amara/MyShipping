
using DataAccessLayer.DbContext;
using DataAccessLayer.UserModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Localization;
using WebApi.Hubs;
using WebApi.Services;
using Business.Contracts;
using Business.Services;
using Business.Services.Logging.Middleware;
using WebApi.Logging.Middleware;

namespace WebApi
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            RegisterServicesHelper.RegisterServices(builder);

            builder.Services.AddControllers();
            builder.Services.AddEndpointsApiExplorer();

            var app = builder.Build();

            var startupLogger = app.Services.GetRequiredService<ILogger<Program>>();
            var sendGridApiKey = app.Configuration["SendGrid:ApiKey"];
            var sendGridFromEmail = app.Configuration["SendGrid:FromEmail"];
            var sendGridFromName = app.Configuration["SendGrid:FromName"];

            if (string.IsNullOrWhiteSpace(sendGridApiKey) || sendGridApiKey.Contains("YOUR-API-KEY", StringComparison.OrdinalIgnoreCase))
            {
                startupLogger.LogWarning("SendGrid:ApiKey is missing or placeholder. Forgot-password emails will not be sent.");
            }

            if (string.IsNullOrWhiteSpace(sendGridFromEmail))
            {
                startupLogger.LogWarning("SendGrid:FromEmail is missing. Forgot-password emails may fail to send.");
            }

            if (string.IsNullOrWhiteSpace(sendGridFromName))
            {
                startupLogger.LogWarning("SendGrid:FromName is missing. Default sender name will be used.");
            }
           

            // ---------------------------------------------------------------
            // PIPELINE (order = order of execution on the way IN)
            // ---------------------------------------------------------------

            // [1] Enricher (reads IP, email, user into HttpContext.Items)
            app.UseBusinessLogging();

            // [2] Request body buffering (lets the enricher read the JSON body without consuming it)
            app.Use(async (context, next) =>
            {
               // app.Logger.LogInformation(">>> [2] Buffering: BEFORE next");

                if (context.Request.ContentType?.Contains("application/json") == true)
                {
                    context.Request.EnableBuffering();
                }

                await next();

                //app.Logger.LogInformation("<<< [2] Buffering: AFTER next");
            });

            // [3] Correlation id
            app.UseCorrelationId();

            // [4] Request/response logging (writes a line only for 5xx or slow requests)
            app.UseMiddleware<RequestResponseLoggingMiddleware>();

            // [5] Security headers
            app.Use(async (context, next) =>
            {
                //app.Logger.LogInformation(">>> [5] SecurityHeaders: BEFORE next");

                context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
                context.Response.Headers.Append("X-Frame-Options", "DENY");
                context.Response.Headers.Append("X-XSS-Protection", "0");

                if (app.Environment.IsProduction())
                {
                    context.Response.Headers.Append("Strict-Transport-Security",
                        "max-age=31536000; includeSubDomains");
                }

                // Prevent caching of API responses
                if (context.Request.Path.StartsWithSegments("/api"))
                {
                    context.Response.Headers.Append("Cache-Control", "no-store");
                }

                await next();

                //app.Logger.LogInformation("<<< [5] SecurityHeaders: AFTER next");
            });

            if (app.Environment.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
                app.UseSwagger();
                app.UseSwaggerUI();
            }
            else
            {
                app.UseExceptionHandler("/Error");
                app.UseHsts();
            }
           

            app.UseHttpsRedirection();

            app.UseStaticFiles();

            var apiLocalizationOptions = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<RequestLocalizationOptions>>().Value;
            app.UseRequestLocalization(apiLocalizationOptions);

            // Routing (BEFORE CORS): decides WHICH controller action matches the URL
            app.UseRouting();

            // [6] After routing: the endpoint is now known
            app.Use(async (context, next) =>
            {
                //var endpoint = context.GetEndpoint()?.DisplayName ?? "none (no endpoint matched)";
                //app.Logger.LogInformation(">>> [6] AfterRouting: matched endpoint = {Endpoint}", endpoint);

                await next();

                //app.Logger.LogInformation("<<< [6] AfterRouting: AFTER next");
            });

            // CORS (after UseRouting, before UseAuthentication)
            app.UseCors("AllowFrontend");

            // Rate limiting (before authentication)
            app.UseRateLimiter();

            app.UseAuthentication();
            app.UseAuthorization();

            // [7] After authorization: the user is known now, and a 401 or 403 would NOT get this far
            app.Use(async (context, next) =>
            {
                //app.Logger.LogInformation(">>> [7] AfterAuth: IsAuthenticated={Auth}, User={User}",
                //    context.User.Identity?.IsAuthenticated, context.User.Identity?.Name ?? "none");

                await next();

                //app.Logger.LogInformation("<<< [7] AfterAuth: AFTER next");
            });

            // Map endpoints (SignalR hub MUST have CORS applied)
            app.MapHub<NotificationHub>("/hubs/NotificationHub")
               .RequireCors("AllowFrontend");

            app.MapControllers();

            app.Run();
        }
    }
}



















