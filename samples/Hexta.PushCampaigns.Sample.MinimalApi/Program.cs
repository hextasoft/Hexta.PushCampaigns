// Phase 1 placeholder. The sample is filled in once the public API exists (phase 6):
// registration, configuration, send to one device, many devices, a topic, custom data,
// error handling and CancellationToken flow. See docs/api-design.md for the planned calls.

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/", () => "Hexta.PushCampaigns sample: not implemented yet.");

app.Run();
