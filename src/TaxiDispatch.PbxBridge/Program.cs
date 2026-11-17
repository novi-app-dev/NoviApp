using Microsoft.Extensions.Options;
using TaxiDispatch.PbxBridge;

// Asterisk / FreePBX → TaxiDispatch: listens to AMI call events and reports calls to the API (see docs/asterisk.md).
var builder = Host.CreateApplicationBuilder(args);

builder.Services.Configure<AmiOptions>(builder.Configuration.GetSection(AmiOptions.Section));
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<AmiOptions>>().Value);

var apiUrl = builder.Configuration["Api:BaseUrl"];
var apiKey = builder.Configuration["Api:Key"];
if (string.IsNullOrWhiteSpace(apiUrl) || string.IsNullOrWhiteSpace(apiKey))
    throw new InvalidOperationException("Set Api:BaseUrl and Api:Key (the API's Pbx:ApiKey)");

builder.Services.AddHttpClient<IDispatchApi, DispatchApiClient>(c =>
{
    c.BaseAddress = new Uri(apiUrl.TrimEnd('/') + "/");
    c.Timeout = TimeSpan.FromSeconds(5);
    c.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("TaxiDispatch-PbxBridge/1.0");
});
builder.Services.AddSingleton<CallTracker>();
builder.Services.AddHostedService<AmiWorker>();

builder.Build().Run();
