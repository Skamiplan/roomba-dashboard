using RoombaSharp.Auth;
using RoombaSharp.Config;
using RoombaSharp.Mqtt;
using RoombaControl.Api.Hubs;
using RoombaControl.Api.Mqtt;

var builder = WebApplication.CreateBuilder(args);

// Optional local credentials file (gitignored) in addition to user-secrets / env vars.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
// Load user-secrets in ALL environments (not just Development) so the robot credentials
// are available no matter how the exe is launched. This is a local, single-user app.
builder.Configuration.AddUserSecrets<Program>();

const string DevCors = "dev-cors";
builder.Services.AddCors(o => o.AddPolicy(DevCors, p => p
    .WithOrigins("http://localhost:5173", "http://127.0.0.1:5173")
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));

// Bind iRobot credentials once and hand them to the library via DI.
builder.Services.AddSingleton(builder.Configuration.GetSection(RoombaSettings.SectionName).Get<RoombaSettings>() ?? new RoombaSettings());

builder.Services.AddControllers();
builder.Services.AddSignalR();
builder.Services.AddHttpClient<IRobotCloudClient>();
builder.Services.AddHttpClient<RoombaSharp.Services.MapService>();
builder.Services.AddHttpClient<RoombaSharp.Services.ScheduleService>();
builder.Services.AddSingleton<RoombaMqttClient>();
builder.Services.AddSingleton<RoombaService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<RoombaService>());

var app = builder.Build();

app.UseCors(DevCors);
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapControllers();                       // REST API (see Controllers/)
app.MapHub<RoombaHub>("/hub/roomba");       // SignalR live state push
app.MapFallbackToFile("index.html");        // SPA client-side routing

app.Run();
