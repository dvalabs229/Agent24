using Agent24.Models;

namespace Agent24.Services;

/// <summary>
/// Connecte = session démarrée côté wuzapi. Lie = numéro WhatsApp lié (QR scanné).
/// Numero = chiffres du numéro lié, ou null s'il est inconnu.
/// </summary>
public record StatutWhatsApp(bool Connecte, bool Lie, string? Numero = null);

/// <summary>
/// Toutes les méthodes agissent sur la session wuzapi du commerce passé en paramètre
/// (son TokenWuzapi). Elles lèvent InvalidOperationException si ce commerce n'a pas de session wuzapi.
/// </summary>
public interface IMessagerie
{
    Task<StatutWhatsApp> ObtenirStatutAsync(Commerce commerce, CancellationToken ct = default);
    Task ConnecterAsync(Commerce commerce, CancellationToken ct = default);
    /// <summary>Définit l'URL du webhook de l'utilisateur wuzapi du commerce (celle de Wuzapi:WebhookUrl).</summary>
    Task ConfigurerWebhookAsync(Commerce commerce, CancellationToken ct = default);
    /// <summary>
    /// Règle la clé HMAC (WUZAPI_HMAC_KEY) de l'utilisateur wuzapi du commerce : sans elle, wuzapi ne signe pas
    /// ses webhooks. Ne fait rien (avertissement) si la clé est absente ; si wuzapi la refuse,
    /// journalise le code de réponse sans lever d'exception.
    /// </summary>
    Task ConfigurerHmacAsync(Commerce commerce, CancellationToken ct = default);
    /// <summary>Retourne le QR code (data URI PNG) ou null s'il n'est pas encore prêt.</summary>
    Task<string?> ObtenirQrAsync(Commerce commerce, CancellationToken ct = default);
    /// <summary>
    /// Envoie un texte. "numero" est l'identifiant complet du chat tel que reçu (ex. 1646...@lid).
    /// Retourne l'identifiant du message envoyé, ou null si wuzapi ne le renvoie pas.
    /// Lève une exception si l'envoi échoue.
    /// </summary>
    Task<string?> EnvoyerTexteAsync(Commerce commerce, string numero, string texte, CancellationToken ct = default);
    /// <summary>Délie le numéro : il faudra rescanner un QR code.</summary>
    Task DeconnecterAsync(Commerce commerce, CancellationToken ct = default);
}
