using MediaLib.Web.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);

var api = new Uri(builder.Configuration["ApiBaseUrl"] ?? "https://localhost:7100/");

builder.Services.AddAuthorizationCore();
builder.Services.AddSingleton(new ApiOptions(api));
builder.Services.AddSingleton<AssistantUi>();
builder.Services.AddSingleton<TokenStorage>();
builder.Services.AddSingleton<AuthSession>();
builder.Services.AddTransient<AuthTokenHandler>();
builder.Services.AddScoped<JwtAuthStateProvider>();
builder.Services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<JwtAuthStateProvider>());

builder.Services.AddHttpClient("Api", c => { c.BaseAddress = api; c.Timeout = TimeSpan.FromMinutes(4); })
    .AddHttpMessageHandler<AuthTokenHandler>();
builder.Services.AddHttpClient("ApiAnonyme", c => c.BaseAddress = api);
builder.Services.AddScoped<MediaLibApi>();

await builder.Build().RunAsync();