namespace Agent24.Services;

/// <summary>Connecte = session démarrée côté wuzapi. Lie = numéro WhatsApp lié (QR scanné).</summary>
public record StatutWhatsApp(bool Connecte, bool Lie);

public interface IMessagerie
{
    Task<StatutWhatsApp> ObtenirStatutAsync(CancellationToken ct = default);
    Task ConnecterAsync(CancellationToken ct = default);
    /// <summary>Définit l'URL du webhook de l'utilisateur wuzapi (celle de Wuzapi:WebhookUrl).</summary>
    Task ConfigurerWebhookAsync(CancellationToken ct = default);
    /// <summary>
    /// Règle la clé HMAC (WUZAPI_HMAC_KEY) de l'utilisateur wuzapi : sans elle, wuzapi ne signe pas
    /// ses webhooks. Ne fait rien (avertissement) si la clé est absente ; si wuzapi la refuse,
    /// journalise le code de réponse sans lever d'exception.
    /// </summary>
    Task ConfigurerHmacAsync(CancellationToken ct = default);
    /// <summary>Retourne le QR code (data URI PNG) ou null s'il n'est pas encore prêt.</summary>
    Task<string?> ObtenirQrAsync(CancellationToken ct = default);
    /// <summary>
    /// Envoie un texte. "numero" est l'identifiant complet du chat tel que reçu (ex. 1646...@lid).
    /// Retourne l'identifiant du message envoyé, ou null si wuzapi ne le renvoie pas.
    /// Lève une exception si l'envoi échoue.
    /// </summary>
    Task<string?> EnvoyerTexteAsync(string numero, string texte, CancellationToken ct = default);
    /// <summary>Délie le numéro : il faudra rescanner un QR code.</summary>
    Task DeconnecterAsync(CancellationToken ct = default);
}
