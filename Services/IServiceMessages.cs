using Agent24.Models;

namespace Agent24.Services;

public interface IServiceMessages
{
    /// <summary>
    /// Enregistre un message reçu d'un client, dans la conversation (commerceId, numeroClient), retrouvée ou créée.
    /// Retourne le message enregistré, ou null s'il existait déjà dans cette conversation (même IdExterne).
    /// "nomClient" (facultatif) est le nom d'affichage WhatsApp du client : il est enregistré
    /// à la création de la conversation et mis à jour s'il change. Null ou vide = on ne touche à rien.
    /// </summary>
    Task<Message?> EnregistrerEntrantAsync(
        int commerceId, string numeroClient, string? nomClient, string idExterne, string texte, DateTime dateMessage,
        CancellationToken ct = default);
}
