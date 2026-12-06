using Agent24.Data;
using Agent24.Hubs;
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

    // Pages sans cache (navigateur ou proxy) : après déconnexion, le bouton Retour ne ré-affiche pas
    // les conversations ni le QR code d'un commerçant sur un appareil partagé.
    o.Filters.Add(new ResponseCacheAttribute { NoStore = true, Location = ResponseCacheLocation.None });
});

// Base de données SQLite (chaîne de connexion "Defaut" dans appsettings.json).
builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Defaut")));

// Comptes (ASP.NET Core Identity, sans l'interface Razor Pages fournie : nos propres pages /Compte/...).
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(o =>
    {
        o.Password.RequiredLength = 8;
        // Seule règle : 8 caractères minimum (annoncée sur la page d'inscription).
        o.Password.RequireNonAlphanumeric = false;
        o.Password.RequireDigit = false;
        o.Password.RequireLowercase = false;
        o.Password.RequireUppercase = false;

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
    // Hors développement, le cookie de session n'est envoyé qu'en HTTPS (même derrière un proxy qui fait le HTTPS).
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
});

builder.Services.AddScoped<IServiceMessages, ServiceMessages>();

// Quota de messages gratuits (section "Quota" de appsettings.json).
builder.Services.AddScoped<ServiceQuota>();

// Commerce de l'utilisateur connecté : à utiliser dans les contrôleurs uniquement (jamais en arrière-plan).
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICommerceCourant, CommerceCourant>();

// Conversion des heures (stockées en UTC) vers le fuseau FuseauHoraire de appsettings.json, pour l'affichage.
builder.Services.AddSingleton<ConvertisseurHeure>();

// File en mémoire des messages à traiter + service d'arrière-plan qui la lit.
builder.Services.AddSingleton<FileMessages>();

// Traitement par lot : le planificateur regroupe les rafales, TraitementLot traite un lot (section "Rafales" de appsettings.json).
builder.Services.AddSingleton<TraitementLot>();
builder.Services.AddSingleton<PlanificateurRafales>();

// Fichiers reçus des clients (vocaux, images, stickers) : section "Medias" de appsettings.json.
builder.Services.AddSingleton<StockageMedias>();

// Temps réel (SignalR fait partie d'ASP.NET Core) : le serveur prévient les navigateurs d'un commerce.
builder.Services.AddSignalR();
builder.Services.AddSingleton<NotificateurConversations>();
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
// Transcription des vocaux : API compatible OpenAI (Groq par défaut). La clé vient du secret Codespaces TRANSCRIPTION_API_KEY.
builder.Services.Configure<TranscriptionOptions>(o =>
{
    builder.Configuration.GetSection("Transcription").Bind(o);
    o.ApiKey = builder.Configuration["TRANSCRIPTION_API_KEY"] ?? "";
});
builder.Services.AddHttpClient<ITranscripteur, TranscripteurWhisper>((sp, client) =>
{
    var o = sp.GetRequiredService<IOptions<TranscriptionOptions>>().Value;
    client.BaseAddress = new Uri(o.BaseUrl.EndsWith('/') ? o.BaseUrl : o.BaseUrl + "/");
    client.Timeout = TimeSpan.FromSeconds(Math.Max(1, o.DelaiSecondes));
});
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
        var commerceExemple = new Commerce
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
        };
        db.Commerces.Add(commerceExemple);
        db.SaveChanges(); // pour obtenir l'Id du commerce

        commerceExemple.GenererSessionWuzapi();
        db.SaveChanges();
    }

    // Reprise de la v1 (une seule fois) : le premier commerce sans session wuzapi reprend l'utilisateur wuzapi
    // unique de la v1 (Wuzapi:UserName et Wuzapi:UserToken), pour que le numéro WhatsApp déjà lié continue de
    // fonctionner. C'est le seul endroit qui lit ces deux valeurs.
    var wuzapi = scope.ServiceProvider.GetRequiredService<IOptions<WuzapiOptions>>().Value;
    var commerceAReprendre = db.Commerces
        .Where(c => string.IsNullOrEmpty(c.NomSessionWuzapi) || string.IsNullOrEmpty(c.TokenWuzapi))
        .OrderBy(c => c.Id)
        .FirstOrDefault();

    if (commerceAReprendre is not null)
    {
        if (string.IsNullOrWhiteSpace(wuzapi.UserName) || string.IsNullOrWhiteSpace(wuzapi.UserToken))
        {
            app.Logger.LogWarning(
                "Le commerce {CommerceId} n'a pas de session wuzapi et Wuzapi:UserName / Wuzapi:UserToken sont vides : reprise impossible.",
                commerceAReprendre.Id);
        }
        else if (db.Commerces.Any(c => c.NomSessionWuzapi == wuzapi.UserName || c.TokenWuzapi == wuzapi.UserToken))
        {
            // Un autre commerce porte déjà ce nom ou ce jeton : l'index unique refuserait la reprise.
            app.Logger.LogWarning(
                "Le commerce {CommerceId} n'a pas de session wuzapi, mais le nom ou le jeton de la v1 appartient déjà à un autre commerce : reprise ignorée.",
                commerceAReprendre.Id);
        }
        else
        {
            commerceAReprendre.NomSessionWuzapi = wuzapi.UserName;
            commerceAReprendre.TokenWuzapi = wuzapi.UserToken;
            db.SaveChanges();
            app.Logger.LogInformation(
                "Commerce {CommerceId} : session wuzapi {Nom} reprise de la v1", commerceAReprendre.Id, commerceAReprendre.NomSessionWuzapi);
        }
    }

    // Les autres commerces créés avant l'étape 12a n'ont pas non plus de session wuzapi : chacun reçoit la sienne
    // (nom "commerce-<Id>" et jeton aléatoire), comme à la création. Ne fait rien si tous en ont une.
    var sansSession = db.Commerces
        .Where(c => string.IsNullOrEmpty(c.NomSessionWuzapi) || string.IsNullOrEmpty(c.TokenWuzapi))
        .ToList();
    foreach (var autre in sansSession)
    {
        autre.GenererSessionWuzapi();
        app.Logger.LogInformation("Commerce {CommerceId} : session wuzapi {Nom} générée", autre.Id, autre.NomSessionWuzapi);
    }
    if (sansSession.Count > 0) db.SaveChanges();
}

// Au démarrage, on dit à wuzapi où envoyer les événements (webhook), pour chaque commerce qui a une session wuzapi.
// Si wuzapi n'est pas joignable, on journalise l'erreur sans arrêter l'application
// (un échec sur un commerce n'empêche pas de configurer les suivants).
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var messagerie = scope.ServiceProvider.GetRequiredService<IMessagerie>();

    var commerces = db.Commerces
        .AsNoTracking()
        .Where(c => c.TokenWuzapi != null && c.TokenWuzapi != "")
        .OrderBy(c => c.Id)
        .ToList();

    foreach (var commerce in commerces)
    {
        try
        {
            await messagerie.ConfigurerWebhookAsync(commerce);
            await messagerie.ConfigurerHmacAsync(commerce);
        }
        catch (Exception ex)
        {
            app.Logger.LogError(ex, "Impossible de configurer le webhook wuzapi au démarrage pour le commerce {CommerceId}", commerce.Id);
        }
    }
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
    app.UseHttpsRedirection();
}

// Pages d'erreur propres (404, etc.) : la page est rendue par /Vitrine/Erreur, le code HTTP reste le vrai.
app.UseStatusCodePagesWithReExecute("/Vitrine/Erreur", "?code={0}");

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

// Hub SignalR (après l'authentification et l'autorisation) : seuls les comptes connectés peuvent s'y connecter.
app.MapHub<ConversationsHub>("/hubs/conversations");

// Vérification rapide que l'application tourne.
app.MapGet("/health", () => Results.Ok(new { statut = "ok" }));

// La racine du site (/) affiche la vitrine. Les autres adresses gardent la route par défaut :
// /Home reste le tableau de bord, /Conversations, /Commerce, etc. ne changent pas.
// Pas de contrôleur par défaut dans la route suivante : sinon Home/Index s'écrirait « / » (boucle de redirection).
app.MapControllerRoute(
    name: "racine",
    pattern: "",
    defaults: new { controller = "Vitrine", action = "Accueil" })
    .WithStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();
