using Agent24.Data;
using Agent24.Models;
using Agent24.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews(o =>
{
    // Toute action de contrôleur exige un utilisateur connecté, sauf celles marquées [AllowAnonymous]
    // (comptes, page d'erreur, webhook). Ce filtre ne touche ni aux fichiers statiques ni à /health.
    var politiqueConnecte = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
    o.Filters.Add(new AuthorizeFilter(politiqueConnecte));

    // Chaque POST doit porter un jeton anti-falsification (les formulaires Razor l'ajoutent tout seuls),
    // sauf les actions marquées [IgnoreAntiforgeryToken] (le webhook wuzapi).
    o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
});

// Base de données SQLite (chaîne de connexion "Defaut" dans appsettings.json).
builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Defaut")));

// Comptes (ASP.NET Core Identity, sans l'interface Razor Pages fournie : nos propres pages /Compte/...).
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(o =>
    {
        o.Password.RequiredLength = 8;
        o.Password.RequireNonAlphanumeric = false; // pas de caractère spécial obligatoire
        o.Password.RequireDigit = true;            // valeurs par défaut d'Identity, écrites ici pour être visibles
        o.Password.RequireLowercase = true;
        o.Password.RequireUppercase = true;

        o.User.RequireUniqueEmail = true;
        o.SignIn.RequireConfirmedEmail = false;    // pas de confirmation d'e-mail

        // Verrouillage après plusieurs échecs (utilisé par PasswordSignInAsync avec lockoutOnFailure: true).
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddErrorDescriber<DescripteurErreursIdentity>(); // messages d'erreur Identity en français

builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/Compte/Connexion";
    o.ExpireTimeSpan = TimeSpan.FromDays(14);
    o.SlidingExpiration = true;
    o.Cookie.HttpOnly = true;
});

builder.Services.AddScoped<IServiceMessages, ServiceMessages>();

// Commerce de l'utilisateur connecté : à utiliser dans les contrôleurs uniquement (jamais en arrière-plan).
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICommerceCourant, CommerceCourant>();

// Conversion des heures (stockées en UTC) vers le fuseau FuseauHoraire de appsettings.json, pour l'affichage.
builder.Services.AddSingleton<ConvertisseurHeure>();

// File en mémoire des messages à traiter + service d'arrière-plan qui la lit.
builder.Services.AddSingleton<FileMessages>();
builder.Services.AddHostedService<TraitementMessagesService>();

// wuzapi : le jeton admin et la clé HMAC viennent des secrets Codespaces
// WUZAPI_ADMIN_TOKEN et WUZAPI_HMAC_KEY.
builder.Services.Configure<WuzapiOptions>(o =>
{
    builder.Configuration.GetSection("Wuzapi").Bind(o);
    o.AdminToken = builder.Configuration["WUZAPI_ADMIN_TOKEN"] ?? "";
    o.HmacKey = builder.Configuration["WUZAPI_HMAC_KEY"] ?? "";
});
// LLM : "Claude" (Anthropic) ou "Nvidia" (API gratuite pour le développement), selon Llm:Fournisseur.
// Les clés viennent des secrets Codespaces ANTHROPIC_API_KEY et NVIDIA_API_KEY.
builder.Services.Configure<LlmOptions>(o =>
{
    builder.Configuration.GetSection("Llm").Bind(o);
    o.ApiKey = builder.Configuration["ANTHROPIC_API_KEY"] ?? "";
    o.NvidiaApiKey = builder.Configuration["NVIDIA_API_KEY"] ?? "";
});
if (builder.Configuration["Llm:Fournisseur"] == "Nvidia")
{
    builder.Services.AddHttpClient<IFournisseurLlm, NvidiaFournisseurLlm>(client =>
    {
        client.BaseAddress = new Uri("https://integrate.api.nvidia.com/v1/");
        client.Timeout = TimeSpan.FromSeconds(60); // l'API gratuite peut être plus lente
    });
}
else
{
    builder.Services.AddHttpClient<IFournisseurLlm, ClaudeFournisseurLlm>(client =>
    {
        client.BaseAddress = new Uri("https://api.anthropic.com/");
        client.Timeout = TimeSpan.FromSeconds(30);
    });
}
builder.Services.AddHttpClient<IMessagerie, WuzapiMessagerie>((sp, client) =>
{
    var o = sp.GetRequiredService<IOptions<WuzapiOptions>>().Value;
    client.BaseAddress = new Uri(o.BaseUrl);
    client.Timeout = TimeSpan.FromSeconds(10);
});

var app = builder.Build();

// Au démarrage : applique les migrations, puis crée un commerce d'exemple s'il n'y en a aucun
// (pour tester l'agent avant d'avoir la page de configuration).
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate();

    if (!db.Commerces.Any())
    {
        db.Commerces.Add(new Commerce
        {
            Nom = "Ma boutique",
            FicheCommerce = """
                Boutique : Délices d'Afrique, épicerie fine et artisanat.
                Produits et prix :
                - Panier de fruits de saison : 5 000 FCFA
                - Miel local (pot de 500 g) : 3 500 FCFA
                - Sac en tissu wax fait main : 12 000 FCFA
                Horaires : du lundi au samedi, de 9h à 18h. Fermé le dimanche.
                Ton : chaleureux, souriant, tutoiement poli, réponses courtes.
                Consignes : si tu ne connais pas la réponse, propose de transmettre la question au commerçant.
                """
        });
        db.SaveChanges();
    }
}

// Au démarrage, on dit à wuzapi où envoyer les événements (webhook).
// Si wuzapi n'est pas joignable, on journalise l'erreur sans arrêter l'application.
try
{
    using var scope = app.Services.CreateScope();
    var messagerie = scope.ServiceProvider.GetRequiredService<IMessagerie>();
    await messagerie.ConfigurerWebhookAsync();
    await messagerie.ConfigurerHmacAsync();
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
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

// Vérification rapide que l'application tourne.
app.MapGet("/health", () => Results.Ok(new { statut = "ok" }));

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();
