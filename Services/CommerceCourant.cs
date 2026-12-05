using System.Security.Claims;
using Agent24.Data;
using Agent24.Models;
using Microsoft.EntityFrameworkCore;

namespace Agent24.Services;

public class CommerceCourant : ICommerceCourant
{
    private readonly IHttpContextAccessor _http;
    private readonly AppDbContext _db;

    // Mémorisé pour la durée de la requête (le service est scoped) : une seule lecture en base.
    private int? _commerceId;

    public CommerceCourant(IHttpContextAccessor http, AppDbContext db)
    {
        _http = http;
        _db = db;
    }

    public async Task<int> ObtenirCommerceIdAsync(CancellationToken ct = default)
    {
        if (_commerceId is not null) return _commerceId.Value;

        var idUtilisateur = _http.HttpContext?.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(idUtilisateur))
            throw new InvalidOperationException(
                "Aucun utilisateur connecté : le commerce courant n'existe que dans une requête web authentifiée.");

        // Lecture en base (et non une claim du cookie) : toujours à jour, et valable pour les sessions déjà ouvertes.
        var commerceId = await _db.Users
            .Where(u => u.Id == idUtilisateur)
            .Select(u => (int?)u.CommerceId)
            .FirstOrDefaultAsync(ct);

        if (commerceId is null || commerceId == 0)
            throw new InvalidOperationException(
                "L'utilisateur connecté n'est rattaché à aucun commerce (compte introuvable ou CommerceId vide).");

        _commerceId = commerceId;
        return commerceId.Value;
    }

    public async Task<Commerce> ObtenirCommerceAsync(CancellationToken ct = default)
    {
        var commerceId = await ObtenirCommerceIdAsync(ct);
        return await _db.Commerces.FirstAsync(c => c.Id == commerceId, ct);
    }
}
