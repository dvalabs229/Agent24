using Agent24.Data;
using Agent24.Models;
using Agent24.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Agent24.Controllers;

public class ConversationsController : Controller
{
    private const int LongueurApercu = 60;

    private readonly AppDbContext _db;

    public ConversationsController(AppDbContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var commerceId = await ObtenirCommerceIdAsync(ct);
        if (commerceId is null) return NotFound();

        // Une seule requête : le dernier message de chaque conversation est lu par une sous-requête.
        var lignes = await _db.Conversations
            .Where(c => c.CommerceId == commerceId)
            .OrderByDescending(c => c.DateDernierMessage).ThenByDescending(c => c.Id)
            .Select(c => new
            {
                c.Id,
                c.NumeroClient,
                c.Mode,
                c.DateDernierMessage,
                DernierTexte = c.Messages.OrderByDescending(m => m.Id).Select(m => m.Texte).FirstOrDefault()
            })
            .ToListAsync(ct);

        var vm = lignes.Select(l => new ConversationResumeViewModel
        {
            Id = l.Id,
            NumeroClient = l.NumeroClient,
            ApercuDernierMessage = Apercu(l.DernierTexte),
            DateDernierMessage = l.DateDernierMessage,
            Mode = l.Mode
        }).ToList();

        return View(vm);
    }

    public async Task<IActionResult> Detail(int id, CancellationToken ct)
    {
        var commerceId = await ObtenirCommerceIdAsync(ct);
        if (commerceId is null) return NotFound();

        // Le filtre sur CommerceId empêche d'ouvrir la conversation d'un autre commerce.
        // Messages triés par Id : c'est l'ordre d'enregistrement, le même que celui vu par le LLM.
        var vm = await _db.Conversations
            .Where(c => c.Id == id && c.CommerceId == commerceId)
            .Select(c => new DetailConversationViewModel
            {
                Id = c.Id,
                NumeroClient = c.NumeroClient,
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

        if (vm is null) return NotFound();
        return View(vm);
    }

    // Version 1 : un seul commerce, le premier de la base. Plus tard, ce sera le commerce de l'utilisateur connecté.
    private async Task<int?> ObtenirCommerceIdAsync(CancellationToken ct)
    {
        return await _db.Commerces
            .OrderBy(c => c.Id)
            .Select(c => (int?)c.Id)
            .FirstOrDefaultAsync(ct);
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
