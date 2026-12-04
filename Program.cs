using Agent24.Services;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();

// wuzapi : le jeton admin et la clé HMAC viennent des secrets Codespaces
// WUZAPI_ADMIN_TOKEN et WUZAPI_HMAC_KEY.
builder.Services.Configure<WuzapiOptions>(o =>
{
    builder.Configuration.GetSection("Wuzapi").Bind(o);
    o.AdminToken = builder.Configuration["WUZAPI_ADMIN_TOKEN"] ?? "";
    o.HmacKey = builder.Configuration["WUZAPI_HMAC_KEY"] ?? "";
});
builder.Services.AddHttpClient<IMessagerie, WuzapiMessagerie>((sp, client) =>
{
    var o = sp.GetRequiredService<IOptions<WuzapiOptions>>().Value;
    client.BaseAddress = new Uri(o.BaseUrl);
    client.Timeout = TimeSpan.FromSeconds(10);
});

var app = builder.Build();

// Au démarrage, on dit à wuzapi où envoyer les événements (webhook).
// Si wuzapi n'est pas joignable, on journalise l'erreur sans arrêter l'application.
try
{
    using var scope = app.Services.CreateScope();
    var messagerie = scope.ServiceProvider.GetRequiredService<IMessagerie>();
    await messagerie.ConfigurerWebhookAsync();
}
catch (Exception ex)
{
    app.Logger.LogError(ex, "Impossible de configurer le webhook wuzapi au démarrage");
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseRouting();
app.UseAuthorization();

app.MapStaticAssets();

// Vérification rapide que l'application tourne.
app.MapGet("/health", () => Results.Ok(new { statut = "ok" }));

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();
