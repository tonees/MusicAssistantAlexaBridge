using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.Extensions;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);
builder.Configuration.AddHomeAssistantAddonOptions();
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(options =>
{
    options.SingleLine = true;
    options.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
});

builder.Services.AddBridgeServices(builder.Configuration, builder.Environment);
var app = builder.Build();
app.UseBridgeEndpoints();
app.Run();
