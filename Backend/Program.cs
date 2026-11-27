using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using System.Diagnostics;
using System.Diagnostics.Metrics;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHealthChecks();
var otel = builder.Services.AddOpenTelemetry();
// Custom ActivitySource for the application
var endpointActivitySource = new ActivitySource("Example");
var endpointMeter = new Meter("Example", "1.0.0");
var countCalls = endpointMeter.CreateCounter<int>("endpoint.count", description: "Counts the number of endpoint calls");

// Configure OpenTelemetry Resources with the application name
otel.ConfigureResource(resource => resource
    .AddService(serviceName: builder.Environment.ApplicationName));

// Add Metrics for ASP.NET Core and our custom metrics and export to Prometheus
otel.WithMetrics(metrics => metrics
    // Metrics provided by OpenTelemetry
    .AddAspNetCoreInstrumentation()
    .AddMeter(endpointMeter.Name)
    // Metrics provided by ASP.NET Core in .NET 8
    .AddMeter("Microsoft.AspNetCore.Hosting")
    .AddMeter("Microsoft.AspNetCore.Server.Kestrel")
    // Metrics provided by System.Net libraries
    .AddMeter("System.Net.Http")
    .AddMeter("System.Net.NameResolution")
    .AddPrometheusExporter());

// Add Tracing for ASP.NET Core and our custom ActivitySource and export to Jaeger
otel.WithTracing(tracing =>
{
    tracing.AddAspNetCoreInstrumentation();
    tracing.AddHttpClientInstrumentation();
    tracing.AddSource(endpointActivitySource.Name);
    tracing.AddConsoleExporter();
});
var app = builder.Build();

const int AllocationSize = 25 * 1024 * 1024;
var allocations = new List<byte[]>();
var allocationsLock = new object();

app.MapGet("/hc", () => Results.Ok("Healthy"));

app.MapGet("/endpoint", () =>
{
    using var activity = endpointActivitySource.StartActivity("EndpointCall");
    countCalls.Add(1);
    activity?.SetTag("endpoint.name", "/endpoint");
    return "С";
});

app.MapGet("/increase", () =>
{
    try
    {
        lock (allocationsLock)
        {
            allocations.Add(new byte[AllocationSize]);
            return Results.Ok(new
            {
                allocatedBytes = allocations.Count * AllocationSize,
                allocatedMegabytes = allocations.Count * 25
            });
        }
    }
    catch (OutOfMemoryException exception)
    {
        Environment.FailFast("The process ran out of memory.", exception);
        return Results.StatusCode(StatusCodes.Status500InternalServerError);
    }
});




app.MapPrometheusScrapingEndpoint();
app.Run();

