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
    private readonly ConvertisseurHeure _heure;
    private readonly ILogger<HomeController> _log;

    public HomeController(AppDbContext db, IMessagerie messagerie, ConvertisseurHeure heure, ILogger<HomeController> log)
    {
        _db = db;
        _messagerie = messagerie;
        _heure = heure;
        _log = log;
    }

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var vm = new TableauDeBordViewModel
        {
            Whatsapp = await ObtenirEtatWhatsAppAsync(ct)
        };

        // Version 1 : un seul commerce, le premier de la base (comme dans les autres contrôleurs).
        var commerceId = await _db.Commerces
            .OrderBy(c => c.Id)
            .Select(c => (int?)c.Id)
            .FirstOrDefaultAsync(ct);

        if (commerceId is not null)
        {
            vm.NombreConversations = await _db.Conversations
                .CountAsync(c => c.CommerceId == commerceId, ct);

            // « Aujourd'hui » = depuis minuit dans le fuseau du commerçant (les dates de la base sont en UTC).
            var debutJourUtc = _heure.DebutJourUtc();
            vm.MessagesRecusAujourdhui = await _db.Messages
                .CountAsync(m => m.Conversation.CommerceId == commerceId
                    && m.Sens == SensMessage.Entrant
                    && m.DateMessage >= debutJourUtc, ct);
        }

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
            var statut = await _messagerie.ObtenirStatutAsync(delai.Token);
            return statut.Lie ? EtatWhatsApp.Connecte : EtatWhatsApp.NonConnecte;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _log.LogWarning(ex, "Statut WhatsApp indisponible pour le tableau de bord");
            return EtatWhatsApp.Indisponible;
        }
    }
}
