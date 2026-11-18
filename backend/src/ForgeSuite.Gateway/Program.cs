using ForgeSuite.Gateway;

var builder = WebApplication.CreateBuilder(args);

// The Demo stack's one public origin (ADR-020): "/" is the web app, /api, /external and /health the API, /auth
// Keycloak. Routes and addresses come from configuration (ReverseProxy); YARP sends X-Forwarded-For/Proto/Host/Prefix
// to every destination, replacing whatever the client sent.
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);
builder.Services.AddReverseProxy().LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));
builder.Services.AddOptions<SecurityHeadersOptions>().BindConfiguration(SecurityHeadersOptions.Section);
builder.Services.AddGatewayRateLimits();
// One year. localhost, 127.0.0.1 and [::1] stay excluded (ASP.NET Core's default): browsers apply HSTS per host, not
// per port, so a header for "localhost" would force HTTPS on every other local server (Vite, the dev Keycloak).
builder.Services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseSecurityHeaders();
app.UseHsts();
app.UseHttpsRedirection();
app.UseRateLimiter();

app.MapHealthChecks("/gateway/health"); // the gateway itself; the API's readiness is /health/ready, proxied
app.MapReverseProxy();

app.Run();

public partial class Program { }
