using Agent24.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Agent24.Hubs;

// Temps réel : le serveur envoie, le navigateur écoute. Aucune méthode n'est appelable par le navigateur.
// [Authorize] est nécessaire : le filtre global des contrôleurs ne protège pas les hubs.
[Authorize]
public class ConversationsHub : Hub
{
    private readonly AppDbContext _db;

    public ConversationsHub(AppDbContext db)
    {
        _db = db;
    }

    public static string NomGroupe(int commerceId) => $"commerce-{commerceId}";

    // Chaque connexion rejoint le groupe de SON commerce, retrouvé en base à partir du compte connecté
    // (jamais un identifiant envoyé par le navigateur).
    public override async Task OnConnectedAsync()
    {
        var idUtilisateur = Context.UserIdentifier;
        int? commerceId = null;
        if (!string.IsNullOrEmpty(idUtilisateur))
        {
            commerceId = await _db.Users
                .Where(u => u.Id == idUtilisateur)
                .Select(u => (int?)u.CommerceId)
                .FirstOrDefaultAsync(Context.ConnectionAborted);
        }

        if (commerceId is null or 0)
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, NomGroupe(commerceId.Value));
        await base.OnConnectedAsync();
    }
}
