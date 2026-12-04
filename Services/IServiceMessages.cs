using Agent24.Models;

namespace Agent24.Services;

public interface IServiceMessages
{
    /// <summary>
    /// Enregistre un message reçu d'un client (conversation retrouvée ou créée, pour l'unique commerce).
    /// Retourne le message enregistré, ou null s'il existait déjà (même IdExterne).
    /// </summary>
    Task<Message?> EnregistrerEntrantAsync(
        string numeroClient, string idExterne, string texte, DateTime dateMessage,
        CancellationToken ct = default);
}
