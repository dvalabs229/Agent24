using Agent24.Data;
using Agent24.Models;
using Agent24.Services;
using Agent24.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Agent24.Controllers;

public class ConversationsController : Controller
{
    private const int LongueurApercu = 60;

    private readonly AppDbContext _db;
    private readonly IMessagerie _messagerie;
    private readonly ICommerceCourant _commerceCourant;
    private readonly ILogger<ConversationsController> _log;

    public ConversationsController(
        AppDbContext db, IMessagerie messagerie, ICommerceCourant commerceCourant, ILogger<ConversationsController> log)
    {
        _db = db;
        _messagerie = messagerie;
        _commerceCourant = commerceCourant;
        _log = log;
    }

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var commerceId = await _commerceCourant.ObtenirCommerceIdAsync(ct);

        // Une seule requête : le dernier message de chaque conversation est lu par une sous-requête.
        var lignes = await _db.Conversations
            .Where(c => c.CommerceId == commerceId)
            .OrderByDescending(c => c.DateDernierMessage).ThenByDescending(c => c.Id)
            .Select(c => new
            {
                c.Id,
                c.NumeroClient,
                c.NomClient,
                c.Mode,
                c.DateDernierMessage,
                DernierTexte = c.Messages.OrderByDescending(m => m.Id).Select(m => m.Texte).FirstOrDefault()
            })
            .ToListAsync(ct);

        var vm = lignes.Select(l => new ConversationResumeViewModel
        {
            Id = l.Id,
            NomAffichage = NomAffichage(l.NomClient, l.NumeroClient),
            ApercuDernierMessage = Apercu(l.DernierTexte),
            DateDernierMessage = l.DateDernierMessage,
            Mode = l.Mode
        }).ToList();

        return View(vm);
    }

    public async Task<IActionResult> Detail(int id, CancellationToken ct)
    {
        var vm = await ChargerDetailAsync(id, ct);
        if (vm is null) return NotFound();
        return View(vm);
    }

    // Le mode voulu vient du formulaire (et non une simple bascule) : un double clic ou une page
    // devenue périmée ne peuvent pas inverser ce que le commerçant a demandé.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangerMode(int id, ModeConversation mode, CancellationToken ct)
    {
        if (!Enum.IsDefined(mode)) return BadRequest();

        var conversation = await ObtenirConversationAsync(id, ct);
        if (conversation is null) return NotFound();

        conversation.Mode = mode;
        conversation.AttenteResponsable = false; // le commerçant a pris la conversation en charge
        await _db.SaveChangesAsync(ct);

        return RedirectToAction(nameof(Detail), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EnvoyerManuel(
        int id, [FromForm(Name = nameof(DetailConversationViewModel.Envoi))] EnvoiManuelViewModel envoi, CancellationToken ct)
    {
        var conversation = await ObtenirConversationAsync(id, ct);
        if (conversation is null) return NotFound();

        if (ModelState.IsValid)
        {
            var texte = envoi.Texte.Trim();

            // La conversation a été filtrée sur le commerce courant : c'est donc le commerce de la conversation,
            // et c'est sa session wuzapi qui envoie le message.
            var commerce = await _commerceCourant.ObtenirCommerceAsync(ct);
            try
            {
                // On enregistre seulement si wuzapi a accepté le message.
                var idEnvoi = await _messagerie.EnvoyerTexteAsync(commerce, conversation.NumeroClient, texte, ct);

                var maintenant = DateTime.UtcNow;
                _db.Messages.Add(new Message
                {
                    ConversationId = conversation.Id,
                    IdExterne = idEnvoi,
                    Sens = SensMessage.Sortant,
                    Texte = texte,
                    DateMessage = maintenant,
                    Traite = true,
                    EnvoyeParCommercant = true
                });
                conversation.DateDernierMessage = maintenant;
                conversation.Mode = ModeConversation.Humain; // le commerçant prend la main
                conversation.AttenteResponsable = false;
                await _db.SaveChangesAsync(ct);

                TempData["Confirmation"] = "Message envoyé. La conversation est en mode Humain : l'agent ne répond plus.";
                return RedirectToAction(nameof(Detail), new { id });
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                _log.LogWarning(ex, "Envoi manuel impossible (conversation {ConversationId})", conversation.Id);
                ModelState.AddModelError("",
                    "Le message n'a pas été envoyé : wuzapi est injoignable ou WhatsApp n'est pas connecté. " +
                    "Vérifiez que wuzapi est démarré (port 8080) et que le numéro est lié (page WhatsApp), puis réessayez.");
            }
            catch (InvalidOperationException ex)
            {
                // Par exemple : variable WUZAPI_ADMIN_TOKEN absente ou commerce sans session wuzapi.
                // Le détail reste dans le journal : il n'est jamais affiché au commerçant.
                _log.LogWarning(ex, "Envoi manuel impossible (conversation {ConversationId})", conversation.Id);
                ModelState.AddModelError("",
                    "Le message n'a pas été envoyé : la connexion WhatsApp de votre commerce n'est pas disponible. Réessayez dans quelques instants.");
            }
        }

        // Formulaire invalide ou envoi échoué : on réaffiche la page, avec le texte déjà saisi.
        var vm = await ChargerDetailAsync(id, ct);
        if (vm is null) return NotFound();
        vm.Envoi = envoi ?? new EnvoiManuelViewModel();
        return View(nameof(Detail), vm);
    }

    // Le filtre sur CommerceId empêche d'ouvrir la conversation d'un autre commerce.
    // Messages triés par Id : c'est l'ordre d'enregistrement, le même que celui vu par le LLM.
    private async Task<DetailConversationViewModel?> ChargerDetailAsync(int id, CancellationToken ct)
    {
        var commerceId = await _commerceCourant.ObtenirCommerceIdAsync(ct);

        var conversation = await _db.Conversations
            .Where(c => c.Id == id && c.CommerceId == commerceId)
            .Select(c => new
            {
                c.Id,
                c.NumeroClient,
                c.NomClient,
                c.Mode,
                Messages = c.Messages
                    .OrderBy(m => m.Id)
                    .Select(m => new MessageConversationViewModel
                    {
                        Texte = m.Texte,
                        DateMessage = m.DateMessage,
                        Sortant = m.Sens == SensMessage.Sortant
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (conversation is null) return null;

        return new DetailConversationViewModel
        {
            Id = conversation.Id,
            NomAffichage = NomAffichage(conversation.NomClient, conversation.NumeroClient),
            Mode = conversation.Mode,
            Messages = conversation.Messages
        };
    }

    // L'entité (suivie par EF) d'une conversation du commerce courant, ou null.
    private async Task<Conversation?> ObtenirConversationAsync(int id, CancellationToken ct)
    {
        var commerceId = await _commerceCourant.ObtenirCommerceIdAsync(ct);

        return await _db.Conversations
            .FirstOrDefaultAsync(c => c.Id == id && c.CommerceId == commerceId, ct);
    }

    // Ce que le commerçant voit : le nom du client s'il est connu, sinon son identifiant WhatsApp
    // sans le suffixe (@s.whatsapp.net ou @lid). Affichage seulement : NumeroClient reste intact en base.
    private static string NomAffichage(string? nomClient, string numeroClient)
    {
        if (!string.IsNullOrWhiteSpace(nomClient)) return nomClient.Trim();

        var arobase = numeroClient.IndexOf('@');
        return arobase > 0 ? numeroClient[..arobase] : numeroClient;
    }

    // Aperçu sur une seule ligne, limité à 60 caractères.
    private static string Apercu(string? texte)
    {
        if (string.IsNullOrWhiteSpace(texte)) return "";

        var t = texte.Replace("\r", " ").Replace("\n", " ").Trim();
        if (t.Length <= LongueurApercu) return t;

        var n = LongueurApercu;
        if (char.IsHighSurrogate(t[n - 1])) n--; // ne pas couper un emoji en deux
        return t[..n] + "…";
    }
}
