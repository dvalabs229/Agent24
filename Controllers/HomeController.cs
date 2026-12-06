using System.Diagnostics;
using Agent24.Data;
using Agent24.Models;
using Agent24.Services;
using Agent24.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Agent24.Controllers;

public class HomeController : Controller
{
    // Au-delà, l'accueil affiche « indisponible » plutôt que de faire attendre la page.
    private static readonly TimeSpan DelaiStatutWhatsApp = TimeSpan.FromSeconds(3);

    private readonly AppDbContext _db;
    private readonly IMessagerie _messagerie;
    private readonly ICommerceCourant _commerceCourant;
    private readonly ConvertisseurHeure _heure;
    private readonly ServiceQuota _quota;
    private readonly ILogger<HomeController> _log;

    public HomeController(
        AppDbContext db, IMessagerie messagerie, ICommerceCourant commerceCourant, ConvertisseurHeure heure, ServiceQuota quota, ILogger<HomeController> log)
    {
        _db = db;
        _messagerie = messagerie;
        _commerceCourant = commerceCourant;
        _heure = heure;
        _quota = quota;
        _log = log;
    }

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var commerce = await _commerceCourant.ObtenirCommerceAsync(ct);
        var whatsapp = await ObtenirEtatWhatsAppAsync(ct);

        var vm = new TableauDeBordViewModel
        {
            NomCommerce = commerce.Nom,
            Whatsapp = whatsapp,
            AgentConfigure = !string.IsNullOrWhiteSpace(commerce.FicheCommerce)
        };

        // « Aujourd'hui » = depuis minuit dans le fuseau du commerçant (les dates de la base sont en UTC).
        var debutJourUtc = _heure.DebutJourUtc();
        vm.MessagesRecusAujourdhui = await _db.Messages
            .CountAsync(m => m.Conversation.CommerceId == commerce.Id
                && m.Sens == SensMessage.Entrant
                && m.DateMessage >= debutJourUtc, ct);

        // Seules les vraies réponses de l'agent : ni les messages du commerçant, ni les messages d'attente.
        vm.ReponsesAgentAujourdhui = await _db.Messages
            .CountAsync(m => m.Conversation.CommerceId == commerce.Id
                && m.Sens == SensMessage.Sortant
                && !m.EnvoyeParCommercant
                && !m.EstMessageAttente
                && m.DateMessage >= debutJourUtc, ct);

        // Quota : réponses de l'agent sur tout l'historique, par rapport à la limite.
        var utilises = await _quota.CompterUtilisesAsync(commerce.Id, ct);
        var limite = _quota.Limite;
        vm.PourcentageQuota = limite <= 0 ? 100 : Math.Min(100, (int)Math.Round(100.0 * utilises / limite));
        vm.EtatAgent = CalculEtatAgent.Calculer(vm.WhatsappLie, commerce.AgentEnPause, utilises, limite);

        return View(vm);
    }

    // Page d'erreur : accessible sans connexion (une erreur peut survenir avant toute connexion).
    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }

    // Jamais d'exception ici : si wuzapi est injoignable, lent ou répond de travers, la page s'affiche quand même.
    private async Task<EtatWhatsApp> ObtenirEtatWhatsAppAsync(CancellationToken ct)
    {
        using var delai = CancellationTokenSource.CreateLinkedTokenSource(ct);
        delai.CancelAfter(DelaiStatutWhatsApp);

        try
        {
            var commerce = await _commerceCourant.ObtenirCommerceAsync(delai.Token);
            var statut = await _messagerie.ObtenirStatutAsync(commerce, delai.Token);
            return statut.Lie ? EtatWhatsApp.Connecte : EtatWhatsApp.NonConnecte;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _log.LogWarning(ex, "Statut WhatsApp indisponible pour le tableau de bord");
            return EtatWhatsApp.Indisponible;
        }
    }
}
