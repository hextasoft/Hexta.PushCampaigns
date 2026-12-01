using Hexta.PushCampaigns;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.SkiaSharp;
using Hexta.PushCampaigns.Sample.Campaigns;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;

// A runnable host for the campaign packages: the endpoints, the Entity Framework Core store on SQLite, local picture
// storage, ~20 seeded people across languages and time zones, a push provider that only logs (no keys needed) or
// Firebase, and Web Push for browsers.
// See README.md. Development only: the sign-in below lets anyone act as anyone.

var builder = WebApplication.CreateBuilder(args);
if (!builder.Environment.IsDevelopment())
{
    throw new InvalidOperationException("This sample signs everyone in without a password and runs in Development only.");
}

var folder = builder.Environment.ContentRootPath;
var imageFolder = Path.Combine(folder, "push-images");
var imageBaseUrl = new Uri(builder.Configuration["Sample:ImageBaseUrl"] ?? "https://localhost:7180/push-images/");

builder.Services.AddDbContext<SampleDb>(x => x.UseSqlite("Data Source=" + Path.Combine(folder, "sample.db")));

// Dev-only sign-in: every request is the platform admin, unless X-Dev-User (or ?devUser=) names a seeded person.
builder.Services.AddAuthentication(DevSignIn.SchemeName).AddScheme<AuthenticationSchemeOptions, DevSignIn>(DevSignIn.SchemeName, null);
builder.Services.AddAuthorization(x =>
{
    x.AddPolicy("PlatformAdmin", p => p.RequireRole("admin"));
    x.AddPolicy("TenantAdmin", p => p.RequireRole("owner"));
});
builder.Services.AddCors(x => x.AddDefaultPolicy(p => p
    .WithOrigins("http://localhost:4200", "http://localhost:4300") // the Angular and React demos
    .AllowAnyHeader()
    .AllowAnyMethod()
    .WithExposedHeaders("Content-Disposition")));

var push = builder.Services.AddPushCampaigns(builder.Configuration.GetSection(PushCampaignsOptions.SectionName));

// Real sending only when a service-account key file is named; its contents are read by the Firebase provider alone.
var credentialFile = Environment.GetEnvironmentVariable("HEXTA_PUSH_FIREBASE_CREDENTIALS");
if (!string.IsNullOrWhiteSpace(credentialFile))
{
    push.AddFirebase(x => x.CredentialFile = credentialFile);
}
else
{
    push.AddProvider<LoggingPushProvider>();
}

// Browsers through Web Push next to it (ADR 0015): phones and anything that names no provider go to the default one,
// browsers to Campaigns:Providers:Browser. VAPID keys: see SampleWebPush.
builder.Services.Configure<PushCampaignsOptions>(x => x.DefaultProvider ??= string.IsNullOrWhiteSpace(credentialFile) ? "Logging" : "Firebase");
push.AddSampleWebPush(builder);

push.AddCampaigns(builder.Configuration.GetSection(CampaignOptions.SectionName))
    .AddAudienceSource<SampleAudience>()
    .AddEntityFrameworkStore<SampleDb>()
    .AddCampaignEndpoints<SampleCallers>()
    .AddCampaignDispatcherService()
    .AddLocalFolderImageStore(imageFolder, imageBaseUrl)
    .AddSkiaSharpImageProcessor();

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    await SampleData.SeedAsync(scope.ServiceProvider, app.Lifetime.ApplicationStopping);
}

app.UseCors();
Directory.CreateDirectory(imageFolder);

// The browser page (index.html) and its service worker (sw.js), for subscribing this browser to Web Push.
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(imageFolder), RequestPath = "/push-images" });
app.UseAuthentication();
app.UseAuthorization();

// The platform's editor (the person is the platform admin) and a shop's editor (the person owns shop-1).
app.MapPushCampaigns("/api/push", PushSenderKind.Platform);
app.MapPushCampaigns("/api/shop/push", PushSenderKind.Tenant);

// The page needs the public key to subscribe (applicationServerKey); it is public by design.
app.MapGet("/sample/vapid-public-key", (IConfiguration configuration) =>
    Results.Ok(new { publicKey = configuration["PushCampaigns:WebPush:PublicKey"] }));
app.MapGet("/sample/people", () => Results.Ok(SampleData.People.Select(x => new { id = x.Id, name = x.Name })));

await app.RunAsync();
