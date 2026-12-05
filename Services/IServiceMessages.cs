using Agent24.Models;

namespace Agent24.Services;

public interface IServiceMessages
{
    /// <summary>
    /// Enregistre un message reçu d'un client (conversation retrouvée ou créée, pour l'unique commerce).
    /// Retourne le message enregistré, ou null s'il existait déjà (même IdExterne).
    /// "nomClient" (facultatif) est le nom d'affichage WhatsApp du client : il est enregistré
    /// à la création de la conversation et mis à jour s'il change. Null ou vide = on ne touche à rien.
    /// </summary>
    Task<Message?> EnregistrerEntrantAsync(
        string numeroClient, string? nomClient, string idExterne, string texte, DateTime dateMessage,
        CancellationToken ct = default);
}
