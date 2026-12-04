namespace Agent24.Services;

/// <summary>Connecte = session démarrée côté wuzapi. Lie = numéro WhatsApp lié (QR scanné).</summary>
public record StatutWhatsApp(bool Connecte, bool Lie);

public interface IMessagerie
{
    Task<StatutWhatsApp> ObtenirStatutAsync(CancellationToken ct = default);
    Task ConnecterAsync(CancellationToken ct = default);
    /// <summary>Définit l'URL du webhook de l'utilisateur wuzapi (celle de Wuzapi:WebhookUrl).</summary>
    Task ConfigurerWebhookAsync(CancellationToken ct = default);
    /// <summary>Retourne le QR code (data URI PNG) ou null s'il n'est pas encore prêt.</summary>
    Task<string?> ObtenirQrAsync(CancellationToken ct = default);
    /// <summary>Délie le numéro : il faudra rescanner un QR code.</summary>
    Task DeconnecterAsync(CancellationToken ct = default);
}
